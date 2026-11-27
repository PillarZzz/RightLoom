using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RightLoom
{
    internal static class ActionRunner
    {
        internal static int Run(string[] args)
        {
            if (args.Length < 3)
                return 2;
            string action = args[1];
            string pipe = "", template = null;
            int batch = 50;
            for (int i = 2; i < args.Length - 1; i += 2)
            {
                if (i + 1 >= args.Length - 1)
                    return 2;
                string value = args[i + 1];
                switch (args[i])
                {
                    case "--batch-ms":
                        if (!Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out batch) || batch > 5000)
                            return 2;
                        break;
                    case "--template":
                        template = value;
                        break;
                    case "--pipe":
                        pipe = value;
                        break;
                    default:
                        return 2;
                }
            }
            string path = args[args.Length - 1];
            if (String.IsNullOrWhiteSpace(path))
                return 2;
            path = Path.GetFullPath(path);
            if (action == "open-wt" || action == "custom-cmd")
                return Launch(action, template, path);
            switch (action)
            {
                case "copy-path-no-quotes":
                case "copy-path-slash":
                case "copy-file-name":
                case "copy-file-stem":
                case "copy-sha256":
                    break;
                default:
                    ActionDefinition custom = new ActionCatalog(AppPaths.Data).Load()
                        .FirstOrDefault(a => a.Id == action && a.Enabled);
                    return custom == null ? 2 : Launch("custom-cmd", custom.Template, path);
            }

            Action<IEnumerable<string>> copy = delegate (IEnumerable<string> paths)
            {
                string result = String.Join("\r\n", paths.Select(p => ConvertPath(action, p)));
                NativeMethods.CopyText(result);
            };
            if (batch == 0)
                copy(new[] { path });
            else
                RunnerBatch.Collect(action, pipe, path, batch, copy);
            return 0;
        }

        internal static string ConvertPath(string action, string path)
        {
            switch (action)
            {
                case "copy-path-slash":
                    return path.Replace('\\', '/');
                case "copy-file-name":
                    return Path.GetFileName(path);
                case "copy-file-stem":
                    return Path.GetFileNameWithoutExtension(path);
                case "copy-sha256":
                    using (SHA256 hash = SHA256.Create())
                    using (FileStream input = File.OpenRead(path))
                        return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
                default:
                    return path;
            }
        }

        internal static string Quote(string value)
        {
            // Windows doubles backslashes before a closing or embedded quote.
            StringBuilder text = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\')
                {
                    ++slashes;
                    continue;
                }
                text.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
                text.Append(c);
                slashes = 0;
            }
            return text.Append('\\', slashes * 2).Append('"').ToString();
        }

        private static int Launch(string action, string template, string path)
        {
            ProcessStartInfo start = LaunchInfo(action, template, path);
            if (start == null)
                return 2;
            using (Process process = Process.Start(start))
                return process == null ? 1 : 0;
        }

        internal static ProcessStartInfo LaunchInfo(string action, string template, string path)
        {
            string dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            string exe = "wt.exe";
            string arguments = "-d " + Quote(dir);
            if (action == "custom-cmd")
            {
                if (String.IsNullOrWhiteSpace(template))
                    return null;
                string[] parts = NativeMethods.SplitCommand(template.Trim());
                if (parts.Length == 0 || String.IsNullOrEmpty(parts[0]))
                    return null;
                Dictionary<string, string> values = new Dictionary<string, string>
                {
                    { "{path}", path }, { "{dir}", dir }, { "{name}", Path.GetFileName(path) },
                    { "{ext}", Path.GetExtension(path) }
                };
                exe = parts[0];
                arguments = String.Join(" ", parts.Skip(1).Select(part =>
                    Quote(Regex.Replace(part, @"\{(?:path|dir|name|ext)\}", m => values[m.Value]))));
            }
            return new ProcessStartInfo(exe, arguments)
            {
                WorkingDirectory = dir,
                UseShellExecute = false
            };
        }
    }
}
