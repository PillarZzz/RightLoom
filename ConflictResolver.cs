using System;

namespace RightLoom
{
    internal enum Resolution { Hide, Rekey, Shift, Block }

    internal sealed class ConflictResolver
    {
        private readonly OverrideEngine overrides;

        internal ConflictResolver(OverrideEngine overrides)
        {
            this.overrides = overrides;
        }

        internal string Apply(HotkeyOwner owner, Resolution action, char key, MenuIndex index)
        {
            MenuEntry entry = owner.Entry;
            if (entry == null || owner.Source == HotkeySource.SystemBuiltin)
                throw new InvalidOperationException("该菜单项只读。");
            switch (action)
            {
                case Resolution.Hide:
                    return overrides.SetStaticHidden(entry, true);
                case Resolution.Shift:
                    return overrides.SetStaticShiftOnly(entry, true);
                case Resolution.Rekey:
                    if (key < 'A' || key > 'Z')
                        throw new ArgumentException("请选择 A–Z 中的一个键。");
                    return overrides.SetStaticCaption(entry, MnemonicParser.Rewrite(entry.Caption, key));
                case Resolution.Block:
                    string tx = overrides.SetComBlocked(entry, true);
                    foreach (MenuEntry alias in index.Related(entry))
                    {
                        alias.UserBlocked = entry.UserBlocked;
                        alias.Changed();
                    }
                    return tx;
                default:
                    throw new ArgumentOutOfRangeException("action");
            }
        }
    }
}
