using System;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class OverrideEngine
    {
        private readonly IRegistryGateway registry;
        private readonly TransactionStore store;
        private readonly Action notify;

        internal OverrideEngine(IRegistryGateway registry, TransactionStore store, Action notify)
        {
            this.registry = registry;
            this.store = store;
            this.notify = notify;
        }

        private static void StaticOnly(MenuEntry entry)
        {
            if (entry == null || entry.IsCom)
                throw new ArgumentException("请选择静态菜单项。");
        }

        private string Change(string summary, string path, string name, string value, bool presenceOnly = false)
        {
            string id = store.SetOverride(summary, path, name,
                value == null ? null : RegistryData.From(RegistryValueKind.String, value), presenceOnly: presenceOnly);
            if (id != null)
                notify();
            return id;
        }

        private string Marker(MenuEntry entry, string name, bool enabled, string summary)
        {
            StaticOnly(entry);
            bool machineMarker = registry.Read(true, entry.Path, name) != null;
            if (!enabled && machineMarker)
                throw new InvalidOperationException("此设置来自计算机，当前用户无法解除。");
            bool present = machineMarker || registry.Read(false, entry.Path, name) != null;
            string id = present == enabled ? null : Change(summary + " · " + entry.Title, entry.Path, name, enabled ? "" : null);
            entry.UserKey = registry.KeyExists(false, entry.Path);
            return id;
        }

        internal string SetStaticHidden(MenuEntry entry, bool hide)
        {
            string id = Marker(entry, "LegacyDisable", hide, hide ? "隐藏菜单" : "显示菜单");
            entry.Hidden = hide;
            entry.Changed();
            return id;
        }

        internal string SetStaticShiftOnly(MenuEntry entry, bool shiftOnly)
        {
            string id = Marker(entry, "Extended", shiftOnly, shiftOnly ? "移入 Shift" : "移出 Shift");
            entry.Shift = shiftOnly;
            entry.Changed();
            return id;
        }

        internal string SetStaticCaption(MenuEntry entry, string newCaption)
        {
            StaticOnly(entry);
            if (String.IsNullOrWhiteSpace(MnemonicParser.Display(newCaption)) || newCaption.IndexOf('\0') >= 0)
                throw new ArgumentException("请输入菜单标题。");
            string id = Change("修改菜单标题 · " + entry.Title, entry.Path, "MUIVerb", newCaption);
            entry.Caption = NativeMethods.ResolveTitle(newCaption);
            entry.UserKey = true;
            entry.Changed();
            return id;
        }

        internal string SetComBlocked(MenuEntry entry, bool blocked)
        {
            if (entry == null || !entry.IsCom || entry.Com.Id == null)
                throw new ArgumentException("此扩展缺少有效的 CLSID。");
            string id = SetClsidBlocked(entry.Com.Id, entry.Title, blocked);
            const string path = WindowsRegistryGateway.Blocked;
            entry.MachineBlocked = registry.Read(true, path, entry.Com.Id) != null;
            entry.UserBlocked = registry.Read(false, path, entry.Com.Id) != null;
            entry.Changed();
            return id;
        }

        internal string SetClsidBlocked(string clsid, string friendlyName, bool blocked)
        {
            Guid guid;
            if (!Guid.TryParse(clsid, out guid))
                throw new ArgumentException("此扩展缺少有效的 CLSID。");
            string id = guid.ToString("B").ToUpperInvariant();
            const string path = WindowsRegistryGateway.Blocked;
            bool machine = registry.Read(true, path, id) != null;
            if (!blocked && machine)
                throw new InvalidOperationException("此扩展已由计算机屏蔽。");
            if (blocked == (machine || registry.Read(false, path, id) != null))
                return null;
            return Change((blocked ? "屏蔽扩展 · " : "恢复扩展 · ") + friendlyName,
                path, id, blocked ? "RightLoom: " + friendlyName : null, true);
        }
    }
}
