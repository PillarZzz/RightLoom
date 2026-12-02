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

        internal const string Ima = "{00000000-CAFE-4000-8000-000000000001}";
        internal const string Baidu = "{00000000-CAFE-4000-8000-000000000002}";
        internal const string Archive = "{00000000-CAFE-4000-8000-000000000003}";
        private const string Copilot = "{00000000-CAFE-4000-8000-000000000004}";
        private const string Foxit = "{00000000-CAFE-4000-8000-000000000005}";
        private const string Photos = "{00000000-CAFE-4000-8000-000000000008}";
        private const string PixPin = "{00000000-CAFE-4000-8000-000000000006}";
        private static readonly Lazy<string> RightLoomIcon = new Lazy<string>(delegate
        {
            var icon = new MenuIconExtractor().FromRegistration(new MenuEntry { Icon = typeof(App).Assembly.Location });
            var scale = new System.Windows.Media.ScaleTransform(16.0 / icon.PixelWidth, 16.0 / icon.PixelHeight);
            return MenuIconExtractor.Encode(new System.Windows.Media.Imaging.TransformedBitmap(icon, scale));
        });

        internal void SeedStudio()
        {
            Set(@"Classes\SystemFileAssociations\.png\shell\rotate", "", "向右旋转(&T)");
            foreach (var pair in new[] { new[] { Ima,"腾讯 ima" }, new[] { Baidu,"百度网盘" }, new[] { Archive,"Bandizip" },
                new[] { Copilot,"Microsoft" },new[] { Foxit,"福昕 PDF" }, new[] { PixPin,"PixPin" }, new[] { Photos,"Microsoft" } })
            {
                Set(@"Classes\CLSID\" + pair[0],"",pair[1]);
                Set(@"Classes\PackagedCom\ClassIndex\" + pair[0],"DisplayName",pair[1]);
            }
            foreach (string id in new[] { Ima,Baidu,Archive })
                Set(@"Classes\*\shellex\ContextMenuHandlers\" + id,"",id);
            Set(@"Classes\*\shell\ArchiveExport","","旧版归档工具");
            Set(@"Classes\*\shell\ArchiveExport\command","",ActionRunner.Quote(@"C:\旧版归档工具\ArchiveExport.exe") + " \"%1\"");
            Set(@"Classes\Folder\shellex\ContextMenuHandlers\旧版云同步入口","","{00000000-CAFE-4000-8000-000000000007}");
        }

        private void Set(string path,string name,string value)
        {
            Write(path,name,RegistryData.From(Microsoft.Win32.RegistryValueKind.String,value));
        }

        internal static ProbeResult Menu(ProbeTarget target)
        {
            var result = new ProbeResult();
            Action<string,string,bool,string> add = (label,verb,sub,icon) =>
            {
                var item = ProbeItem.Create(label,verb,sub,result.Items.Count);
                item.IsDefault = verb == "open";
                item.IconPng = icon == "RightLoom" ? RightLoomIcon.Value : PreviewIcons.Png(icon);
                result.Items.Add(item);
            };
            Action line = () => result.Items.Add(new ProbeItem { IsSeparator = true, RawText = "", DisplayName = "", Position = result.Items.Count });
            add("打开(&O)","open",false,null);
            if (target.Extension == ".png")
            {
                add("使用“照片”编辑",Photos,false,"Photos");
                add("使用 PixPin 贴图",PixPin,false,"PixPin");
                add("向右旋转(&T)","rotate",false,null);
            }
            else
            {
                add("询问 Copilot",Copilot,false,"Copilot");
                add("在福昕高级PDF编辑器中转换成PDF",Foxit,false,"Foxit");
                if (target.Extension == ".zip")
                    add("全部解压缩(&T)...","extract",false,null);
            }
            line();
            add("复制路径（无引号）(&F)","RightLoom.copy-path-no-quotes",false,"RightLoom");
            add("添加到压缩文件 (Bandizip)","",true,"Bandizip");
            line();
            add("上传到百度网盘","",false,"Baidu");
            add("上传至ima知识库","",false,"ima");
            add("使用ima解读","",false,"ima");
            line();
            add("剪切(&T)","cut",false,null);
            add("复制(&C)","copy",false,null);
            add("删除(&D)","delete",false,null);
            line();
            add("属性(&R)","properties",false,null);
            result.Attributions.Add(new ProbeAttribution { Clsid = Ima, Labels = new[] { "上传至ima知识库","使用ima解读" } });
            result.Attributions.Add(new ProbeAttribution { Clsid = Baidu, Labels = new[] { "上传到百度网盘" } });
            result.Attributions.Add(new ProbeAttribution { Clsid = Archive, Labels = new[] { "添加到压缩文件 (Bandizip)" } });
            return result;
        }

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
