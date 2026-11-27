using System;
using System.IO;

namespace RightLoom
{
    internal sealed class Settings
    {
        public string Theme
        {
            get; set;
        }

        public Settings()
        {
            Theme = "system";
        }

        internal static Settings Load()
        {
            Settings value = AtomicJson.Read<Settings>(Path.Combine(AppPaths.Data, "settings.json")) ?? new Settings();
            if (value.Theme != "dark" && value.Theme != "light")
                value.Theme = "system";
            return value;
        }

        internal void Save()
        {
            AtomicJson.Save(Path.Combine(AppPaths.Data, "settings.json"), this);
        }
    }
}
