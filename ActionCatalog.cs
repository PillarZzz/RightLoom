using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace RightLoom
{
    internal sealed class ActionDefinition
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Key { get; set; }
        public MenuScene Scopes { get; set; }
        public string Template { get; set; }
        public bool Multiple { get; set; }
        public bool Enabled { get; set; }
        public bool MigratedLegacy { get; set; }

        public ActionDefinition()
        {
            Key = "";
            Multiple = true;
            Scopes = MenuScene.AllFiles;
        }

        internal ActionDefinition Copy()
        {
            return (ActionDefinition)MemberwiseClone();
        }

        internal void Validate()
        {
            if (!Regex.IsMatch(Id ?? "", @"\A[a-z0-9][a-z0-9-]{0,79}\z") || Id == "custom-cmd")
                throw new ArgumentException("动作标识无效。");
            if (String.IsNullOrWhiteSpace(Title) || Title.Any(Char.IsControl))
                throw new ArgumentException("请输入单行标题。");
            Key = (Key ?? "").Trim().ToUpperInvariant();
            if (Key.Length != 0 && (Key.Length != 1 || Key[0] < 'A' || Key[0] > 'Z'))
                throw new ArgumentException("快捷键限一个 A–Z 字母。");
            if ((int)Scopes == 0 || ((int)Scopes & ~31) != 0)
                throw new ArgumentException("请至少选择一个场景。");
            if (!ActionCatalog.IsBuiltin(Id) && (String.IsNullOrWhiteSpace(Template) || Template.Any(Char.IsControl)))
                throw new ArgumentException("请输入可执行程序及其参数。");
        }
    }

    internal sealed class ActionCatalog
    {
        private static readonly ActionDefinition[] Defaults =
        {
            Preset("copy-path-no-quotes", "复制路径（无引号）", 3, "F"),
            Preset("copy-path-slash", "复制正斜杠路径", 3, ""),
            Preset("copy-file-name", "仅复制文件名", 3, ""),
            Preset("copy-file-stem", "复制无后缀文件名", 1, ""),
            Preset("copy-sha256", "复制 SHA256", 1, ""),
            Preset("open-wt", "在此处打开终端", 14, "")
        };
        private readonly string file;
        internal ActionCatalog(string directory)
        {
            file = Path.Combine(directory, "actions.json");
        }

        private static ActionDefinition Preset(string id, string title, int scenes, string key)
        {
            return new ActionDefinition { Id = id, Title = title, Key = key, Scopes = (MenuScene)scenes,
                Multiple = id != "open-wt" };
        }

        internal static bool IsBuiltin(string id)
        {
            return Defaults.Any(a => a.Id == id);
        }

        internal List<ActionDefinition> Load()
        {
            var records = AtomicJson.Read<List<Dictionary<string, object>>>(file);
            if (records == null)
                throw new InvalidDataException("动作库数据无效。");
            List<ActionDefinition> rows = new List<ActionDefinition>();
            var serializer = new JavaScriptSerializer();
            foreach (var fields in records.Where(r => r != null))
            {
                ActionDefinition row = serializer.ConvertToType<ActionDefinition>(fields);
                ActionDefinition preset = Defaults.FirstOrDefault(a => a.Id == row.Id);
                if (preset != null)
                {
                    if (!fields.ContainsKey("Key"))
                        row.Key = preset.Key;
                    if (!fields.ContainsKey("Scopes") || row.Scopes == 0)
                        row.Scopes = preset.Scopes;
                    if (!fields.ContainsKey("Multiple"))
                        row.Multiple = preset.Multiple;
                }
                rows.Add(row);
            }
            foreach (ActionDefinition preset in Defaults)
            {
                ActionDefinition found = rows.FirstOrDefault(a => a.Id == preset.Id);
                if (found == null)
                    rows.Add(preset.Copy());
                else
                {
                    if (String.IsNullOrWhiteSpace(found.Title))
                        found.Title = preset.Title;
                    if (found.Scopes == 0)
                        found.Scopes = preset.Scopes;
                }
            }
            foreach (ActionDefinition row in rows)
            {
                row.Key = row.Key ?? "";
                if (row.Scopes == 0)
                    row.Scopes = MenuScene.AllFiles;
            }
            if (rows.GroupBy(a => a.Id).Any(g => g.Count() > 1))
                throw new InvalidDataException("动作库内存在重复标识。");
            return rows;
        }

        internal bool Exists { get { return File.Exists(file); } }

        internal void Save(List<ActionDefinition> rows)
        {
            AtomicJson.Save(file, rows);
        }

        internal void RemoveDefaultFile()
        {
            var serializer = new JavaScriptSerializer();
            if (serializer.Serialize(Load().OrderBy(a => a.Id)) == serializer.Serialize(Defaults.OrderBy(a => a.Id)))
                File.Delete(file);
        }

        internal void Restore(List<ActionBackup> backups)
        {
            if (backups.Count == 0)
                return;
            List<ActionDefinition> rows = Load();
            var serializer = new JavaScriptSerializer();
            string before = serializer.Serialize(rows);
            foreach (ActionBackup backup in backups)
            {
                int index = rows.FindIndex(a => a.Id == backup.Id);
                if (backup.Prior == null)
                    rows.RemoveAll(a => a.Id == backup.Id);
                else if (index >= 0)
                    rows[index] = backup.Prior;
                else
                    rows.Add(backup.Prior);
            }
            if (serializer.Serialize(rows) != before)
                Save(rows);
        }

        // Called under the transaction mutex, including crash recovery and undo.
        internal void Replace(string id, ActionDefinition value)
        {
            List<ActionDefinition> rows = Load();
            int index = rows.FindIndex(a => a.Id == id);
            if (value == null)
                rows.RemoveAll(a => a.Id == id);
            else if (index >= 0)
                rows[index] = value;
            else
                rows.Add(value);
            AtomicJson.Save(file, rows);
        }
    }
}
