using System;
using System.IO;
using Microsoft.Win32;

namespace RightLoom
{
    internal interface IRegistryGateway
    {
        string[] SubKeys(bool machine, string path);
        string[] ValueNames(bool machine, string path);
        bool KeyExists(bool machine, string path);
        RegistryData Read(bool machine, string path, string name);
        void Write(string path, string name, RegistryData data);
        void RemoveIfEmpty(string path);
    }

    internal sealed class WindowsRegistryGateway : IRegistryGateway
    {
        internal const string Classes = "Classes";
        internal const string Theme = @"Microsoft\Windows\CurrentVersion\Themes\Personalize";
        internal const string Blocked = @"Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
        internal const string FileExts = @"Microsoft\Windows\CurrentVersion\Explorer\FileExts\";
        internal string HkcuRootPrefix
        {
            get; private set;
        }
        internal string HklmRootPrefix
        {
            get; private set;
        }
        private readonly RegistryHive machineHive;

        internal WindowsRegistryGateway() : this("Software", "Software", RegistryHive.LocalMachine)
        {
        }

        internal WindowsRegistryGateway(string hkcuRootPrefix, string hklmRootPrefix, RegistryHive machineHive)
        {
            HkcuRootPrefix = hkcuRootPrefix;
            HklmRootPrefix = hklmRootPrefix;
            this.machineHive = machineHive;
        }

        internal static string RegistryLeaf(string path)
        {
            return path.Substring(path.LastIndexOf('\\') + 1);
        }

        internal static WindowsRegistryGateway ForSession()
        {
            string token = Environment.GetEnvironmentVariable("RIGHTLOOM_TEST_ID");
            if (token == null)
                return new WindowsRegistryGateway();
            Guid id = Guid.ParseExact(token, "N");
            string prefix = @"Software\RightLoom.Test." + id.ToString("N");
            return new WindowsRegistryGateway(prefix + @"\User", prefix + @"\Machine", RegistryHive.CurrentUser);
        }

        private string Full(bool machine, string path, bool ancestor, bool preference = false)
        {
            if (String.IsNullOrEmpty(path) || path.IndexOf('\0') >= 0 || path.EndsWith("\\", StringComparison.Ordinal) ||
                path.Contains(@"\\") || !(path.Equals(Classes, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(Classes + "\\", StringComparison.OrdinalIgnoreCase) ||
                path.Equals(Blocked, StringComparison.OrdinalIgnoreCase) ||
                (preference && !machine && IsUserChoice(path)) ||
                (preference && path.Equals(Theme, StringComparison.OrdinalIgnoreCase)) ||
                (ancestor && Blocked.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase))))
                throw new ArgumentException("Invalid logical registry path.");
            return (machine ? HklmRootPrefix : HkcuRootPrefix) + "\\" + path;
        }

        private static bool IsUserChoice(string path)
        {
            const string suffix = @"\UserChoice";
            return path.StartsWith(FileExts, StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
                path.Length > FileExts.Length + suffix.Length &&
                FileTypeScanner.ValidExtension(path.Substring(FileExts.Length, path.Length - FileExts.Length - suffix.Length));
        }

        internal RegistryKey OpenAssociation(string scope)
        {
            string path = Full(false, @"Classes\" + scope, false);
            if (Environment.GetEnvironmentVariable("RIGHTLOOM_TEST_ID") == null)
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64))
                    return root.OpenSubKey(scope);
            }
            using (var root = Root(false))
                return root.OpenSubKey(path) ?? root.OpenSubKey(Full(true, @"Classes\" + scope, false));
        }

        public string[] SubKeys(bool machine, string path)
        {
            using (RegistryKey root = Root(machine))
            using (RegistryKey key = root.OpenSubKey(Full(machine, path, false)))
                return key == null ? new string[0] : key.GetSubKeyNames();
        }

        public string[] ValueNames(bool machine, string path)
        {
            using (RegistryKey root = Root(machine))
            using (RegistryKey key = root.OpenSubKey(Full(machine, path, false)))
                return key == null ? new string[0] : key.GetValueNames();
        }

        private RegistryKey Root(bool machine)
        {
            return RegistryKey.OpenBaseKey(machine ? machineHive : RegistryHive.CurrentUser, RegistryView.Registry64);
        }

        public bool KeyExists(bool machine, string path)
        {
            using (RegistryKey root = Root(machine))
            using (RegistryKey key = root.OpenSubKey(Full(machine, path, true)))
                return key != null;
        }

        public RegistryData Read(bool machine, string path, string name)
        {
            using (RegistryKey root = Root(machine))
            using (RegistryKey key = root.OpenSubKey(Full(machine, path, false, true)))
            {
                if (key == null)
                    return null;
                object missing = new object();
                object value = key.GetValue(name, missing, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (Object.ReferenceEquals(value, missing))
                {
                    if (Array.Exists(key.GetValueNames(), delegate (string n)
                    {
                        return String.Equals(n, name, StringComparison.OrdinalIgnoreCase);
                    }))
                        throw new InvalidDataException("Unsupported registry value type.");
                    return null;
                }
                return RegistryData.From(key.GetValueKind(name), value);
            }
        }

        public void Write(string path, string name, RegistryData data)
        {
            string full = Full(false, path, false);
            using (RegistryKey root = Root(false))
            using (RegistryKey key = data == null ? root.OpenSubKey(full, true) : root.CreateSubKey(full))
            {
                if (data != null)
                    key.SetValue(name, data.Decode(), data.Kind);
                else if (key != null)
                    key.DeleteValue(name, false);
            }
        }

        public void RemoveIfEmpty(string path)
        {
            string full = Full(false, path, true);
            using (RegistryKey root = Root(false))
            {
                using (RegistryKey key = root.OpenSubKey(full))
                {
                    if (key == null || key.ValueCount != 0 || key.SubKeyCount != 0)
                        return;
                }
                root.DeleteSubKey(full, false);
            }
        }
    }
}
