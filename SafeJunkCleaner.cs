using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using Microsoft.Win32;

namespace RightLoom
{
    internal enum SafeJunkKind { OrphanedStaticCommand, BrokenComHandler, DanglingClsidHandler }

    internal sealed class SafeJunkItem
    {
        internal readonly SafeJunkKind Kind;
        internal readonly MenuEntry Entry;
        internal readonly string Reason;

        internal SafeJunkItem(SafeJunkKind kind, MenuEntry entry, string reason)
        {
            Kind = kind;
            Entry = entry;
            Reason = reason;
        }

        internal bool SameEvidence(SafeJunkItem other)
        {
            return Kind == other.Kind && Reason == other.Reason &&
                String.Equals(Entry.Path, other.Entry.Path, StringComparison.OrdinalIgnoreCase) &&
                (!Entry.IsCom || Entry.Com.Id == other.Entry.Com.Id);
        }
    }

    internal sealed class SafeJunkCleaner
    {
        private static readonly string[] CommonExtensions = { ".txt", ".png", ".zip", ".pdf", ".jpg", ".jpeg",
            ".gif", ".webp", ".bmp", ".7z", ".rar", ".docx", ".xlsx", ".mp3", ".mp4" };
        private readonly IRegistryGateway gateway;
        private readonly MergedRegistry registry;
        private readonly TransactionStore store;
        private readonly Action notify;

        internal SafeJunkCleaner(IRegistryGateway gateway, TransactionStore store, Action notify = null)
        {
            this.gateway = gateway;
            registry = new MergedRegistry(gateway);
            this.store = store;
            this.notify = notify;
        }

        internal List<SafeJunkItem> Scan(IEnumerable<string> extensions = null)
        {
            var scanner = new RegistryScanner(gateway, fixedLocalOnly: true);
            var types = new FileTypeScanner(gateway, true);
            MenuIndex index = scanner.Scan();
            var entries = new List<MenuEntry>(index.Entries);
            foreach (string ext in (extensions ?? CommonExtensions).Distinct(StringComparer.OrdinalIgnoreCase))
                entries.AddRange(types.Scan(ext).Entries);
            return Inspect(entries);
        }

        private List<SafeJunkItem> Inspect(IEnumerable<MenuEntry> entries)
        {
            var found = new List<SafeJunkItem>();
            var packageClasses = new Lazy<HashSet<string>>(PackageClasses);
            var checkedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MenuEntry entry in entries)
            {
                if (!checkedPaths.Add(entry.Path) || entry.Hidden || entry.Blocked || entry.Programmatic)
                    continue;
                try
                {
                    var item = entry.IsCom ? InspectHandler(entry) : InspectVerb(entry);
                    if (item != null && (!entry.IsCom || !packageClasses.Value.Contains(entry.Com.Id)))
                        found.Add(item);
                }
                catch (Exception error)
                {
                    if (!(error is IOException || error is UnauthorizedAccessException || error is SecurityException ||
                        error is ArgumentException || error is NotSupportedException || error is InvalidDataException))
                        throw;
                }
            }
            return found;
        }

        private HashSet<string> PackageClasses()
        {
            // An installer may still have its package registration even if
            // Windows is rebuilding the reverse ClassIndex.
            const string packages = @"Classes\PackagedCom\Package";
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (bool machine in new[] { false, true })
                foreach (string package in gateway.SubKeys(machine, packages))
                    foreach (string name in gateway.SubKeys(machine, packages + "\\" + package + @"\Class"))
                    {
                        Guid id;
                        if (Guid.TryParse(name, out id))
                            ids.Add(id.ToString("B"));
                    }
            return ids;
        }

        private SafeJunkItem InspectVerb(MenuEntry entry)
        {
            if (String.IsNullOrWhiteSpace(entry.Command) || entry.BuiltInAction)
                return null;
            string command = entry.Path + @"\command";
            foreach (string marker in new[] { "DelegateExecute", "ExplorerCommandHandler", "SubCommands",
                "ExtendedSubCommandsKey", "CommandStateHandler" })
                if (registry.Value(entry.Path, marker) != null || registry.Value(command, marker) != null)
                    return null;
            if (registry.Value(command, "command") != null ||
                new[] { "DropTarget", "ddeexec", "shell" }.Any(k => Exists(entry.Path + "\\" + k)))
                return null;
            string text = Environment.ExpandEnvironmentVariables(entry.Command).Trim();
            string binary = VendorIdentifier.BinaryPath(text);
            // CreateProcess can try several executable names for an unquoted
            // path containing spaces. A missing last candidate proves nothing.
            string[] arguments = NativeMethods.SplitCommand(text);
            if (arguments.Length == 0 || !String.Equals(arguments[0], binary, StringComparison.Ordinal) ||
                (!text.StartsWith("\"", StringComparison.Ordinal) && binary.Any(Char.IsWhiteSpace)))
                return null;
            if (!binary.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !SafePath(binary))
                return null;
            return MissingOnDisk(binary) ? new SafeJunkItem(SafeJunkKind.OrphanedStaticCommand, entry,
                "程序文件不存在：" + binary) : null;
        }

        private SafeJunkItem InspectHandler(MenuEntry entry)
        {
            string id = entry.Com.Id;
            if (id == null)
                return null;
            RegistryData registered = registry.Value(entry.Path, "");
            Guid parsed;
            if (registered != null && (registered.Kind != RegistryValueKind.String ||
                (!String.IsNullOrEmpty(registered.Scalar) && !Guid.TryParse(registered.Scalar, out parsed))))
                return null;
            string cls = @"Classes\CLSID\" + id;
            if (Exists(@"Classes\PackagedCom\ClassIndex\" + id) || Exists(@"Classes\WOW6432Node\CLSID\" + id))
                return null;
            if (!Exists(cls))
                return new SafeJunkItem(SafeJunkKind.DanglingClsidHandler, entry, "找不到扩展注册：" + id);
            if (new[] { "TreatAs", "AutoTreatAs", "LocalServer32", "InprocHandler32" }.Any(k => Exists(cls + "\\" + k)) ||
                registry.Value(cls, "AppID") != null)
                return null;
            string raw = registry.Text(cls + @"\InprocServer32", "");
            if (String.IsNullOrWhiteSpace(raw))
                return null;
            string binary = Environment.ExpandEnvironmentVariables(raw).Trim().Trim('"');
            if (!binary.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || !SafePath(binary) ||
                entry.Vendor.Microsoft || !String.Equals(binary, entry.Vendor.Path, StringComparison.OrdinalIgnoreCase))
                return null;
            if (MissingOnDisk(binary))
                return new SafeJunkItem(SafeJunkKind.BrokenComHandler, entry, "扩展 DLL 不存在：" + binary);
            if (!entry.Vendor.Unreadable && entry.Vendor.InvalidPe)
                return new SafeJunkItem(SafeJunkKind.BrokenComHandler, entry, "扩展 DLL 的 PE 文件结构损坏：" + binary);
            return null;
        }

        private bool Exists(string path)
        {
            return gateway.KeyExists(false, path) || gateway.KeyExists(true, path);
        }

        internal static bool FixedLocal(string path)
        {
            if (String.IsNullOrEmpty(path) || path.Length < 4 || !Char.IsLetter(path[0]) ||
                path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0 ||
                path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.IndexOfAny(new[] { '%', '/', '*', '?' }) >= 0)
                return false;
            var drive = new DriveInfo(path.Substring(0, 3));
            return drive.DriveType == DriveType.Fixed && drive.IsReady;
        }

        private static bool SafePath(string path)
        {
            try
            {
                if (!FixedLocal(path) || !String.Equals(Path.GetFullPath(path), path, StringComparison.OrdinalIgnoreCase))
                    return false;
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (String.IsNullOrWhiteSpace(windows) || path.StartsWith(windows.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    return false;
                // Look from the root down. A missing path below a junction, offline
                // placeholder or inaccessible ancestor is not evidence of removal.
                string current = Path.GetPathRoot(path);
                foreach (string component in path.Substring(current.Length).Split('\\'))
                {
                    if (component.Length == 0 || component.EndsWith(" ", StringComparison.Ordinal) ||
                        component.EndsWith(".", StringComparison.Ordinal) || component.Contains("~"))
                        return false;
                    current = Path.Combine(current, component);
                    try
                    {
                        FileAttributes attrs = File.GetAttributes(current);
                        if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                            return false;
                    }
                    catch (FileNotFoundException) { break; }
                    catch (DirectoryNotFoundException) { break; }
                }
                return true;
            }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }

        private static bool MissingOnDisk(string path)
        {
            try
            {
                File.GetAttributes(path);
                return false;
            }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
        }

        internal string CleanAll(IEnumerable<SafeJunkItem> items)
        {
            var selected = items.ToList();
            string id = store.WithHistory(delegate (List<Transaction> history)
            {
                // Re-read both the registration and the binary under the writer
                // lock. Installers may have repaired a finding since the scan.
                var fresh = new RegistryScanner(gateway, fixedLocalOnly: true).ScanSelected(selected.Select(i => i.Entry));
                var verified = Inspect(fresh.Entries).Where(i => selected.Any(i.SameEvidence)).ToList();
                var ops = new List<RegistryOp>();
                var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (SafeJunkItem item in verified)
                {
                    MenuEntry entry = item.Entry;
                    if (!entry.IsCom)
                        ops.Add(RegistryOp.Set(entry.Path, "LegacyDisable", "", RegistryValueKind.String));
                    else if (blocked.Add(entry.Com.Id))
                        ops.Add(RegistryOp.Set(WindowsRegistryGateway.Blocked, entry.Com.Id, entry.Title.Trim(), RegistryValueKind.String));
                }
                if (ops.Count == 0)
                    return null;
                string counts = ops.Count == verified.Count ? ops.Count + " 项" :
                    ops.Count + " 项规则 / 覆盖 " + verified.Count + " 处注册";
                return store.ApplyLocked(history, "一键清理安全残留（" + counts + "）", ops, category: "safe-junk");
            });
            if (id != null && notify != null)
                notify();
            return id;
        }
    }
}
