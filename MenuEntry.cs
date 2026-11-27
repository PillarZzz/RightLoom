using System;
using System.ComponentModel;

namespace RightLoom
{
    [Flags]
    internal enum MenuScene
    {
        AllFiles = 1, Folders = 2, DirectoryBackground = 4, DesktopBackground = 8, Drives = 16
    }

    internal sealed class MenuEntry : INotifyPropertyChanged
    {
        internal MenuScene Scenes;
        internal string Path;
        internal string Scope;
        internal string Caption;
        internal string Command;
        internal string DelegateExecute;
        internal string ExplorerCommandHandler;
        internal string Position;
        internal string Icon;
        internal string SubCommands;
        internal string MultiSelectModel;
        internal bool UserKey;
        internal bool MachineKey;
        internal bool MachineCommand;
        internal bool BuiltInAction;
        internal bool Hidden;
        internal bool Shift;
        internal bool Programmatic;
        internal bool MachineHidden;
        internal bool MachineShift;
        internal bool UserBlocked;
        internal bool MachineBlocked;
        internal ComRegistration Com;
        internal VendorInfo Vendor;

        public bool IsCom
        {
            get
            {
                return Com != null;
            }
        }
        public bool Blocked
        {
            get
            {
                return UserBlocked || MachineBlocked;
            }
        }
        public bool Ghost
        {
            get
            {
                return IsCom && !Com.Packaged && (Vendor.Missing || Vendor.InvalidLibrary);
            }
        }
        public bool Active
        {
            get
            {
                return !Hidden && !Blocked && !Programmatic && !Shift && !Ghost;
            }
        }
        public string Title
        {
            get
            {
                return IsCom ? Caption : MnemonicParser.Display(Caption);
            }
        }
        public string Badge
        {
            get
            {
                if (IsCom)
                    return "COM";
                char? key = MnemonicParser.Extract(Caption);
                return key.HasValue ? key.ToString() : "—";
            }
        }
        public string Status
        {
            get
            {
                if (Blocked)
                    return "已屏蔽";
                if (Hidden)
                    return "已隐藏";
                if (Programmatic)
                    return "仅程序调用";
                return Shift ? "Shift 收纳" : "启用";
            }
        }
        public string Origin
        {
            get
            {
                return UserKey ? (MachineKey ? "用户覆写 · 计算机" : "当前用户") : "计算机";
            }
        }
        public string Source
        {
            get
            {
                string owner = Vendor == null ? "" : Vendor.Company;
                if (BuiltInAction)
                    return App.DisplayName + " · 内置动作";
                if (Vendor != null && Vendor.Microsoft)
                    owner = "Microsoft";
                return (String.IsNullOrWhiteSpace(owner) ? Origin : owner) + (IsCom ? " · COM 扩展" : " · 静态命令");
            }
        }
        public bool Shown { get { return IsCom ? !Blocked : !Hidden; } }
        public string ToggleLabel
        {
            get
            {
                return IsCom ? (Blocked ? "恢复" : "屏蔽") : (Hidden ? "启用" : "隐藏");
            }
        }
        public bool CanToggle
        {
            get
            {
                return IsCom ? Com.Id != null && !MachineBlocked : !MachineHidden && !Programmatic;
            }
        }
        internal string RegistryPath
        {
            get
            {
                return (UserKey ? "HKCU" : "HKLM") + @"\Software\" + Path;
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        internal void Changed()
        {
            if (PropertyChanged != null)
                PropertyChanged(this, new PropertyChangedEventArgs(""));
        }
    }
}
