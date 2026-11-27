using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Xml;

namespace RightLoom
{
    // A Blocked value is global. On a cold start the package manifest is the
    // evidence that a blocked verb belongs to this particular file type.
    internal static class PackageMenuScopes
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackagePathByFullName(string packageFullName, ref uint length, StringBuilder path);

        internal static bool Applies(IRegistryGateway gateway, ProbeTarget target, ComRegistration registration)
        {
            string package = registration.PackageName;
            if (String.IsNullOrWhiteSpace(package) || package.Length > 255 ||
                package.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return false;
            try
            {
                var merged = new MergedRegistry(gateway);
                string path = merged.Text(@"Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages\" +
                    package, "PackageRootFolder");
                if (String.IsNullOrEmpty(path) && Environment.GetEnvironmentVariable("RIGHTLOOM_TEST_ID") == null)
                    path = InstalledPath(package);
                if (String.IsNullOrEmpty(path) || !SafeJunkCleaner.FixedLocal(path))
                    return false;
                var settings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = 8 * 1024 * 1024
                };
                using (var stream = new FileStream(Path.Combine(path, "AppxManifest.xml"), FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (var reader = XmlReader.Create(stream, settings))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Extension" ||
                            reader.GetAttribute("Category") != "windows.fileExplorerContextMenus")
                            continue;
                        using (var extension = reader.ReadSubtree())
                            if (HasCommand(extension, target, registration.Id))
                                return true;
                    }
                }
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is XmlException ||
                    error is SecurityException || error is ArgumentException || error is NotSupportedException))
                    throw;
            }
            return false;
        }

        private static string InstalledPath(string package)
        {
            uint length = 0;
            if (GetPackagePathByFullName(package, ref length, null) != 122 || length == 0 || length > 32768)
                return null;
            var path = new StringBuilder((int)length);
            return GetPackagePathByFullName(package, ref length, path) == 0 ? path.ToString() : null;
        }

        private static bool HasCommand(XmlReader extension, ProbeTarget target, string id)
        {
            while (extension.Read())
            {
                if (extension.NodeType != XmlNodeType.Element || extension.LocalName != "ItemType" ||
                    !Matches(target, extension.GetAttribute("Type")))
                    continue;
                using (var type = extension.ReadSubtree())
                {
                    while (type.Read())
                    {
                        Guid clsid;
                        if (type.NodeType == XmlNodeType.Element && type.LocalName == "Verb" &&
                            Guid.TryParse(type.GetAttribute("Clsid"), out clsid) &&
                            String.Equals(clsid.ToString("B"), id, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            return false;
        }

        private static bool Matches(ProbeTarget target, string type)
        {
            string value = (type ?? "").ToLowerInvariant();
            switch (target.Scene)
            {
                case MenuScene.AllFiles:
                    return value == "*" || value == "allfilesystemobjects" ||
                        String.Equals(value, target.Extension, StringComparison.OrdinalIgnoreCase);
                case MenuScene.Folders:
                    return value == "directory" || value == "folder" || value == "allfilesystemobjects";
                case MenuScene.DirectoryBackground: return value == @"directory\background";
                case MenuScene.DesktopBackground: return value == "desktopbackground" || value == @"directory\background";
                case MenuScene.Drives: return value == "drive";
                default: return false;
            }
        }
    }
}
