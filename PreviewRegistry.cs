using System;
using System.Collections.Generic;
using System.Linq;

namespace RightLoom
{
    // The preview process has no backing Windows registry handles.
    internal sealed class PreviewRegistry : IRegistryGateway
    {
        private readonly Dictionary<string, Dictionary<string, RegistryData>> keys =
            new Dictionary<string, Dictionary<string, RegistryData>>(StringComparer.OrdinalIgnoreCase);

        public string[] SubKeys(bool machine, string path)
        {
            string prefix = path + "\\";
            return machine ? new string[0] : keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(k => k.Substring(prefix.Length).Split('\\')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public string[] ValueNames(bool machine, string path)
        {
            return KeyExists(machine, path) ? keys[path].Keys.ToArray() : new string[0];
        }

        public bool KeyExists(bool machine, string path)
        {
            return !machine && keys.ContainsKey(path);
        }

        public RegistryData Read(bool machine, string path, string name)
        {
            RegistryData value;
            return KeyExists(machine, path) && keys[path].TryGetValue(name, out value) ? value : null;
        }

        public void Write(string path, string name, RegistryData data)
        {
            if (data == null)
            {
                if (keys.ContainsKey(path))
                    keys[path].Remove(name);
                return;
            }
            string current = "";
            foreach (string part in path.Split('\\'))
            {
                current = current.Length == 0 ? part : current + "\\" + part;
                if (!keys.ContainsKey(current))
                    keys.Add(current, new Dictionary<string, RegistryData>(StringComparer.OrdinalIgnoreCase));
            }
            keys[path][name] = data;
        }

        public void RemoveIfEmpty(string path)
        {
            if (ValueNames(false, path).Length == 0 && SubKeys(false, path).Length == 0)
                keys.Remove(path);
        }
    }
}
