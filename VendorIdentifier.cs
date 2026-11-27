using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text.RegularExpressions;

namespace RightLoom
{
    internal sealed class VendorInfo
    {
        internal string Path = "";
        internal string Company = "";
        internal string Product = "";
        internal string Description = "";
        internal bool Missing;
        internal bool InvalidLibrary;
        internal bool InvalidPe;
        internal bool Unreadable;

        internal bool Microsoft
        {
            get
            {
                return String.Equals(Company.Trim(), "Microsoft Corporation", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(Company.Trim(), "Microsoft", StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    // Each scan owns its cache. An explicit refresh rechecks replaced or removed files.
    internal sealed class VendorIdentifier
    {
        private readonly Dictionary<string, VendorInfo> cache =
            new Dictionary<string, VendorInfo>(StringComparer.OrdinalIgnoreCase);
        private readonly bool fixedLocalOnly;

        internal VendorIdentifier(bool fixedLocalOnly = false)
        {
            this.fixedLocalOnly = fixedLocalOnly;
        }

        internal static string BinaryPath(string raw)
        {
            string text = Environment.ExpandEnvironmentVariables(raw ?? "").Trim();
            if (text.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = text.IndexOf('"', 1);
                return end < 0 ? "" : text.Substring(1, end - 1);
            }
            Match match = Regex.Match(text, @"^(.+?\.(?:dll|exe|ocx|cpl))(?=\s|,|$)", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : text;
        }

        internal VendorInfo Identify(string raw)
        {
            string path = BinaryPath(raw);
            VendorInfo result;
            if (cache.TryGetValue(path, out result))
                return result;

            result = new VendorInfo { Path = path };
            cache.Add(path, result);
            try
            {
                // Resolve a bare system module without consulting the application's working directory.
                if (path.Length > 0 && path == Path.GetFileName(path))
                    result.Path = Path.Combine(Environment.SystemDirectory, path);
                if (String.IsNullOrEmpty(result.Path) || !Path.IsPathRooted(result.Path))
                {
                    result.Missing = true;
                    return result;
                }
                if (fixedLocalOnly && !SafeJunkCleaner.FixedLocal(result.Path))
                {
                    result.Unreadable = true;
                    return result;
                }
                using (FileStream file = new FileStream(result.Path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (BinaryReader reader = new BinaryReader(file))
                {
                    bool library;
                    result.InvalidPe = !IsPortableExecutable(reader, out library);
                    result.InvalidLibrary = result.InvalidPe || !library;
                }
                FileVersionInfo version = FileVersionInfo.GetVersionInfo(result.Path);
                result.Company = version.CompanyName ?? "";
                result.Product = version.ProductName ?? "";
                result.Description = version.FileDescription ?? "";
            }
            catch (FileNotFoundException)
            {
                result.Missing = true;
            }
            catch (DirectoryNotFoundException)
            {
                result.Missing = true;
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                    error is SecurityException || error is NotSupportedException || error is Win32Exception))
                    throw;
                result.Unreadable = true;
            }
            return result;
        }

        private static bool IsPortableExecutable(BinaryReader reader, out bool library)
        {
            library = false;
            Stream stream = reader.BaseStream;
            if (stream.Length < 64 || reader.ReadUInt16() != 0x5a4d)
                return false;
            stream.Position = 0x3c;
            int header = reader.ReadInt32();
            if (header < 64 || header > stream.Length - 24)
                return false;
            stream.Position = header;
            if (reader.ReadUInt32() != 0x4550)
                return false;
            stream.Position = header + 6L;
            int sections = reader.ReadUInt16();
            stream.Position = header + 20L;
            int optionalSize = reader.ReadUInt16();
            library = (reader.ReadUInt16() & 0x2000) != 0;
            if (sections == 0 || optionalSize < 2)
                return false;
            long table = header + 24L + optionalSize;
            if (table + 40L * sections > stream.Length)
                return false;
            int magic = reader.ReadUInt16();
            if (!((magic == 0x10b && optionalSize >= 96) || (magic == 0x20b && optionalSize >= 112)))
                return false;
            for (int i = 0; i < sections; ++i)
            {
                stream.Position = table + i * 40L + 16;
                long size = reader.ReadUInt32();
                long offset = reader.ReadUInt32();
                if (size != 0 && (offset == 0 || offset + size > stream.Length))
                    return false;
            }
            return true;
        }
    }
}
