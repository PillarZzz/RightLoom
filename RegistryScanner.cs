using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading.Tasks;

namespace RightLoom
{
    internal sealed class MenuIndex
    {
        internal readonly List<MenuEntry> Entries = new List<MenuEntry>();
        internal readonly List<string> Unreadable = new List<string>();
        private readonly Dictionary<string, List<MenuEntry>> handlers =
            new Dictionary<string, List<MenuEntry>>(StringComparer.OrdinalIgnoreCase);

        internal void Add(MenuEntry entry)
        {
            Entries.Add(entry);
            if (!entry.IsCom || entry.Com.Id == null)
                return;
            List<MenuEntry> group;
            if (!handlers.TryGetValue(entry.Com.Id, out group))
                handlers.Add(entry.Com.Id, group = new List<MenuEntry>());
            group.Add(entry);
        }

        internal IEnumerable<MenuEntry> Related(MenuEntry entry)
        {
            if (entry.IsCom && entry.Com.Id != null)
                return handlers[entry.Com.Id];
            return new[] { entry };
        }
    }

    internal sealed class RegistryScanner
    {
        private readonly IRegistryGateway gateway;
        private readonly string executable;
        private readonly bool fixedLocalOnly;
        private readonly MergedRegistry registry;
        private static readonly Dictionary<string, MenuScene> Scopes = new Dictionary<string, MenuScene>
        {
            { "*", MenuScene.AllFiles },
            { "AllFilesystemObjects", MenuScene.AllFiles | MenuScene.Folders },
            { "Directory", MenuScene.Folders },
            { "Folder", MenuScene.Folders },
            { @"Directory\Background", MenuScene.DirectoryBackground | MenuScene.DesktopBackground },
            { "DesktopBackground", MenuScene.DesktopBackground },
            { "Drive", MenuScene.Drives }
        };

        internal static bool SupportsScope(string scope)
        {
            return scope != null && Scopes.Keys.Contains(scope, StringComparer.OrdinalIgnoreCase);
        }

        internal RegistryScanner(IRegistryGateway gateway, string executable = null, bool fixedLocalOnly = false)
        {
            this.gateway = gateway;
            this.fixedLocalOnly = fixedLocalOnly;
            this.executable = executable ?? typeof(App).Assembly.Location;
            registry = new MergedRegistry(gateway);
        }

        internal Task<MenuIndex> ScanAsync()
        {
            return Task.Run(new Func<MenuIndex>(Scan));
        }

        internal MenuIndex Scan()
        {
            return ScanScopes(Scopes);
        }

        internal MenuIndex ScanScene(MenuScene scene, bool handlersOnly = false)
        {
            return ScanScopes(Scopes.Where(s => (s.Value & scene) != 0), handlersOnly);
        }

        internal MenuIndex ScanScopes(IEnumerable<KeyValuePair<string, MenuScene>> scopes, bool handlersOnly = false)
        {
            MenuIndex index = new MenuIndex();
            VendorIdentifier vendors = new VendorIdentifier(fixedLocalOnly);
            ClsidResolver resolver = new ClsidResolver(registry, vendors);
            foreach (var scope in scopes)
                foreach (bool com in handlersOnly ? new[] { true } : new[] { false, true })
                {
                    string parent = @"Classes\" + scope.Key + (com ? @"\shellex\ContextMenuHandlers" : @"\shell");
                    HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (bool machine in new[] { false, true })
                        ReadBranch(index, parent, delegate
                        {
                            names.UnionWith(gateway.SubKeys(machine, parent));
                        });
                    foreach (string name in names)
                    {
                        string path = parent + "\\" + name;
                        ReadEntry(index, path, scope.Key, scope.Value, com, vendors, resolver);
                    }
                }
            index.Entries.Sort(delegate (MenuEntry a, MenuEntry b)
            {
                int order = StringComparer.CurrentCultureIgnoreCase.Compare(a.Title, b.Title);
                return order == 0 ? StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path) : order;
            });
            return index;
        }

        internal MenuIndex ScanSelected(IEnumerable<MenuEntry> entries)
        {
            var index = new MenuIndex();
            var vendors = new VendorIdentifier(fixedLocalOnly);
            var resolver = new ClsidResolver(registry, vendors);
            foreach (MenuEntry entry in entries.Distinct())
                ReadEntry(index, entry.Path, entry.Scope, entry.Scenes, entry.IsCom, vendors, resolver);
            return index;
        }

        private void ReadEntry(MenuIndex index, string path, string scope, MenuScene scenes, bool com, VendorIdentifier vendors, ClsidResolver resolver)
        {
            ReadBranch(index, path, delegate
            {
                var entry = new MenuEntry { Path = path, Scope = scope, Scenes = scenes,
                    UserKey = gateway.KeyExists(false, path), MachineKey = gateway.KeyExists(true, path) };
                if (!entry.UserKey && !entry.MachineKey)
                    return;
                string name = WindowsRegistryGateway.RegistryLeaf(path);
                if (com)
                    ReadHandler(entry, name, resolver);
                else
                    ReadVerb(entry, name, vendors, resolver);
                index.Add(entry);
            });
        }

        internal List<MenuEntry> UpdateAction(MenuIndex index, string id)
        {
            List<MenuEntry> changed = new List<MenuEntry>();
            VendorIdentifier vendors = new VendorIdentifier();
            ClsidResolver resolver = new ClsidResolver(registry, vendors);
            for (int i = 0; i < SceneMap.Values.Length; ++i)
            {
                string path = ActionRegistrar.VerbPath(i, id);
                MenuEntry entry = index.Entries.FirstOrDefault(e => String.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
                bool user = gateway.KeyExists(false, path);
                bool machine = gateway.KeyExists(true, path);
                if (!user && !machine)
                {
                    if (entry != null)
                    {
                        index.Entries.Remove(entry);
                        changed.Add(entry);
                    }
                    continue;
                }
                if (entry == null)
                {
                    entry = new MenuEntry { Path = path, Scope = SceneMap.Classes[i], Scenes = Scopes[SceneMap.Classes[i]] };
                    index.Add(entry);
                }
                entry.UserKey = user;
                entry.MachineKey = machine;
                ReadVerb(entry, "RightLoom." + id, vendors, resolver);
                entry.Changed();
                changed.Add(entry);
            }
            return changed;
        }

        internal static void ReadBranch(MenuIndex index, string path, Action action)
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                if (!(error is UnauthorizedAccessException || error is IOException || error is InvalidDataException ||
                    error is SecurityException || error is ArgumentException || error is NotSupportedException))
                    throw;
                index.Unreadable.Add(path + " — " + error.Message);
            }
        }

        private void ReadVerb(MenuEntry entry, string name, VendorIdentifier vendors, ClsidResolver resolver)
        {
            string path = entry.Path;
            string title = registry.Text(path, "MUIVerb");
            if (String.IsNullOrWhiteSpace(title))
                title = registry.Text(path, "");
            entry.Caption = NativeMethods.ResolveTitle(String.IsNullOrWhiteSpace(title) ? name : title);
            entry.MachineHidden = gateway.Read(true, path, "LegacyDisable") != null;
            entry.Hidden = entry.MachineHidden || gateway.Read(false, path, "LegacyDisable") != null;
            entry.MachineShift = gateway.Read(true, path, "Extended") != null;
            entry.Shift = entry.MachineShift || gateway.Read(false, path, "Extended") != null;
            entry.Programmatic = registry.Value(path, "ProgrammaticAccessOnly") != null;
            entry.Position = registry.Text(path, "Position");
            entry.Icon = registry.Text(path, "Icon");
            entry.SubCommands = registry.Text(path, "SubCommands");
            entry.MultiSelectModel = registry.Text(path, "MultiSelectModel");
            string command = path + @"\command";
            entry.Command = registry.Text(command, "");
            entry.MachineCommand = entry.Command != null && gateway.Read(false, command, "") == null;
            entry.DelegateExecute = registry.Text(command, "DelegateExecute") ?? registry.Text(path, "DelegateExecute");
            entry.ExplorerCommandHandler = registry.Text(path, "ExplorerCommandHandler");
            if (!String.IsNullOrWhiteSpace(entry.DelegateExecute))
                entry.Vendor = resolver.Resolve(entry.DelegateExecute).Server;
            else if (!String.IsNullOrWhiteSpace(entry.Command))
            {
                entry.Vendor = vendors.Identify(entry.Command);
                if (String.Equals(entry.Vendor.Path, executable, StringComparison.OrdinalIgnoreCase))
                {
                    string[] arguments = NativeMethods.SplitCommand(Environment.ExpandEnvironmentVariables(entry.Command));
                    entry.BuiltInAction = arguments.Length >= 3 && arguments[1] == "--run";
                }
            }
        }

        private void ReadHandler(MenuEntry entry, string name, ClsidResolver resolver)
        {
            string id = registry.Text(entry.Path, "");
            Guid parsed;
            entry.Com = resolver.Resolve(Guid.TryParse(id, out parsed) ? id : name);
            entry.Vendor = entry.Com.Implementation ?? entry.Com.Server;
            entry.Caption = String.IsNullOrWhiteSpace(entry.Com.FriendlyName) ? name : entry.Com.FriendlyName;
            if (entry.Com.Id != null)
            {
                entry.UserBlocked = gateway.Read(false, WindowsRegistryGateway.Blocked, entry.Com.Id) != null;
                entry.MachineBlocked = gateway.Read(true, WindowsRegistryGateway.Blocked, entry.Com.Id) != null;
            }
        }
    }
}
