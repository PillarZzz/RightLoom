using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace RightLoom.Tests
{
    internal static class ProbeChecks
    {
        internal static void Run()
        {
            CheckPrivateHivePng();
            IconExtraction();
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            if (!String.Equals(temp, Path.Combine(TestHarness.Sandbox, "Temp"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Probe cleanup requires the private temporary directory.");
            try
            {
                RunChildren();
            }
            finally
            {
                foreach (string file in Directory.GetFiles(temp, "probe-*.hiv"))
                    File.Delete(file);
            }
            TestHarness.Require(Directory.GetFiles(temp, "probe-*.hiv").Length == 0, "parent cleans private hives after probe processes exit");
        }

        [DllImport("gdi32")]
        private static extern IntPtr CreateDIBSection(IntPtr dc, int[] info, uint usage,
            out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32")]
        private static extern bool DeleteObject(IntPtr bitmap);
        [DllImport("user32", ExactSpelling = true)]
        private static extern bool AppendMenuW(IntPtr menu, uint flags, UIntPtr id, [MarshalAs(UnmanagedType.LPWStr)] string label);
        [DllImport("user32", ExactSpelling = true)]
        private static extern bool SetMenuItemInfoW(IntPtr menu, uint position, bool byPosition, ref ShellMenuNative.ItemInfo item);
        [DllImport("user32")]
        private static extern uint GetGuiResources(IntPtr process, uint kind);

        private static IntPtr CreateFixtureBitmap(out IntPtr bits)
        {
            int[] header = { 40, 16, -16, (32 << 16) | 1, 0, 0, 0, 0, 0, 0 };
            IntPtr bitmap = CreateDIBSection(IntPtr.Zero, header, 0, out bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero)
                throw new InvalidOperationException("Cannot create fixture DIB");
            return bitmap;
        }

        private static void CheckPrivateHivePng()
        {
            using (var hive = PrivateUserHive.ForTestSession())
            using (var encoder = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(
                @"CLSID\{27949969-876A-41D7-9447-568F6A35A4DC}"))
            {
                IntPtr bits;
                IntPtr bitmap = CreateFixtureBitmap(out bits);
                try
                {
                    Marshal.WriteInt32(bits, unchecked((int)0xff123456));
                    string png = MenuIconExtractor.FromBitmap(bitmap);
                    using (var stream = new MemoryStream(Convert.FromBase64String(png)))
                    using (var image = new System.Drawing.Bitmap(stream))
                        TestHarness.Require(hive != null && encoder == null &&
                            image.RawFormat.Guid == System.Drawing.Imaging.ImageFormat.Png.Guid &&
                            image.GetPixel(0, 0).ToArgb() == unchecked((int)0xff123456),
                            "menu bitmap encodes as PNG with the WIC PNG encoder absent from private HKCR");
                }
                finally
                {
                    DeleteObject(bitmap);
                }
            }
        }

        private static void BitmapFixture(bool alpha)
        {
            IntPtr bits;
            IntPtr bitmap = CreateFixtureBitmap(out bits);
            try
            {
                var pixels = new byte[16 * 16 * 4];
                pixels[2] = 64;
                pixels[3] = alpha ? (byte)128 : (byte)0;
                Marshal.Copy(pixels, 0, bits, pixels.Length);
                var result = MenuProbe.Read(menu =>
                {
                    var info = new ShellMenuNative.ItemInfo { mask = 0x01 | 0x80 | 0x08, state = 0x1000,
                        bitmap = alpha ? bitmap : new IntPtr(-1), uncheckedBitmap = alpha ? IntPtr.Zero : bitmap };
                    info.size = (uint)Marshal.SizeOf(info);
                    if (!AppendMenuW(menu, 0, new UIntPtr(1), "Fixture(&F)") || !SetMenuItemInfoW(menu, 0, true, ref info))
                        throw new InvalidOperationException("Cannot attach fixture menu bitmap");
                    return 0;
                });
                var item = result.Items.Single();
                var image = MenuIconExtractor.Decode(item.IconPng);
                var straight = new System.Windows.Media.Imaging.FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                straight.CopyPixels(pixels, 64, 0);
                byte[] signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
                if (!Convert.FromBase64String(item.IconPng).Take(8).SequenceEqual(signature) ||
                    !item.IsDefault || !image.IsFrozen || image.PixelWidth != 16 || image.PixelHeight != 16 ||
                    pixels[3] != (alpha ? 128 : 255) || Math.Abs(pixels[2] - (alpha ? 128 : 64)) > 1 ||
                    pixels[7] != (alpha ? 0 : 255))
                    throw new InvalidDataException("Incorrect PNG color, opacity, extent or default flag");
            }
            finally
            {
                if (!DeleteObject(bitmap))
                    throw new InvalidOperationException("Borrowed bitmap was destroyed by the extractor");
            }
        }

        private static void IconExtraction()
        {
            TestHarness.Require(Enumerable.Range(-1,13).All(i => MenuIconExtractor.FromBitmap(new IntPtr(i)) == null),
                "HBMMENU sentinels and null are skipped");
            string file = Path.Combine(TestHarness.Sandbox, "Icon, fixture.exe");
            File.Copy(TestHarness.Shipped, file);
            var entry = new MenuEntry { Icon = ActionRunner.Quote(file) + ",0" };
            var icons = new MenuIconExtractor();
            var image = icons.FromRegistration(entry);
            var command = new MenuEntry { Command = ActionRunner.Quote(file) + " arg" };
            TestHarness.Require(image != null && image.IsFrozen && image.PixelWidth > 0 &&
                Object.ReferenceEquals(image, icons.FromRegistration(command)), "EXE resource and command share a frozen cached icon");
            using (Process process = Process.GetCurrentProcess())
            {
                BitmapFixture(true);
                BitmapFixture(false);
                uint gdi = GetGuiResources(process.Handle, 0), user = GetGuiResources(process.Handle, 1);
                for (int i = 0; i < 24; i++)
                {
                    BitmapFixture(true);
                    BitmapFixture(false);
                    new MenuIconExtractor().FromRegistration(entry);
                }
                TestHarness.Require(GetGuiResources(process.Handle, 0) <= gdi && GetGuiResources(process.Handle, 1) <= user,
                    "repeated HMENU, DIB, DC and HICON extraction leaves GDI and USER handle counts stable");
            }
            using (var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                TestHarness.Require(exclusive.Length > 0, "extracted image holds no file lock");
            File.Delete(file);
        }

        private static void RunChildren()
        {
            string root = Path.Combine(TestHarness.Sandbox, "probe seed");
            Directory.CreateDirectory(root);
            using (PrivateRegistry hive = new PrivateRegistry(root))
            {
                var gateway = WindowsRegistryGateway.ForSession();
                var seed = new TransactionStore(gateway, root);
                const string server = @"Classes\CLSID\" + FixtureId + @"\InprocServer32";
                string assembly = Path.Combine(TestHarness.Sandbox, "Fixture Vendor.dll");
                seed.Apply("private shell class", new[]
                {
                    MenuFixture.Set(@"Classes\*\shell\LoomFixture", "MUIVerb", "Fixture action (&F)"),
                    MenuFixture.Set(@"Classes\*\shell\LoomFixture\command", "", "\"unused program.exe\" \"%1\""),
                    MenuFixture.Set(@"Classes\.png\shellex\ContextMenuHandlers\NoClassFactory", "", MenuFixture.Third),
                    MenuFixture.Set(@"Classes\.png", "FixtureMarker", "private selection"),
                    MenuFixture.Set(@"Classes\CLSID\" + MenuFixture.Third + @"\InprocServer32", "",
                        assembly),
                    MenuFixture.Set(@"Classes\.png\shellex\ContextMenuHandlers\ManagedFixture", "", FixtureId),
                    MenuFixture.Set(server, "", "mscoree.dll"),
                    MenuFixture.Set(server, "ThreadingModel", "Both"),
                    MenuFixture.Set(server, "Class", "MenuFixture.Extension"),
                    MenuFixture.Set(server, "RuntimeVersion", "v4.0.30319"),
                    MenuFixture.Set(server, "Assembly", System.Reflection.AssemblyName.GetAssemblyName(assembly).FullName),
                    MenuFixture.Set(server, "CodeBase", new Uri(assembly).AbsoluteUri)
                });
            }
            string seedFile = Path.Combine(Path.GetTempPath(), "classes-" + TestHarness.Token + ".hiv");
            File.Copy(Path.Combine(root, "registry.hiv"), seedFile);
            CheckResident();
            TestHarness.Require(!Directory.EnumerateDirectories(Path.GetTempPath(), "RightLoom-*").Any(),
                "probe samples and their directories are removed");
            foreach (MenuScene scene in new[] { MenuScene.DirectoryBackground, MenuScene.DesktopBackground, MenuScene.Drives })
            {
                ProbeResult result = Stdout(scene, root);
                TestHarness.Require(result.Items != null && (scene != MenuScene.Drives || result.Items.Count > 0),
                    scene + " returns structured JSON: " + (result.Error ?? result.Items.Count + " items"));
            }
            string output = Path.Combine(root, "invalid.json");
            var png = new ProcessStartInfo(TestHarness.Shipped, "--probe png --attribute true --out " + ActionRunner.Quote(output));
            var attributed = ProbeClient.Run(png, output, 6500);
            TestHarness.Require(attributed.Live && !attributed.Result.Attributions.Any(a => a.Clsid == MenuFixture.Third) &&
                attributed.Result.Items.Any(i => i.Verb == "LoomFixture"), "failed per-CLSID activation leaves complete native PNG menu intact");
            string sample = Path.Combine(root, "fixture.png");
            File.WriteAllBytes(sample, new byte[0]);
            CheckAttribution(sample);
            var bad = new ProcessStartInfo(TestHarness.Shipped, "--probe file " +
                ActionRunner.Quote(Path.Combine(root, "absent")) + " --out " + ActionRunner.Quote(output));
            TestHarness.Require(!ProbeClient.Run(bad, output, 3000).Live && AtomicJson.Read<ProbeResult>(output).Items.Count == 0,
                "invalid target returns structured empty result and registry fallback");
            TestHarness.Require(Stdout(MenuScene.Folders, root).Items.Count > 2, "stdout is valid UTF-8 JSON");
            var slow = new ProcessStartInfo(typeof(TestHarness).Assembly.Location,
                ActionRunner.Quote(TestHarness.Sandbox) + " sleep");
            Stopwatch watch = Stopwatch.StartNew();
            TestHarness.Require(ProbeClient.Run(slow, output, 3000).Message.Contains("超时") &&
                watch.ElapsedMilliseconds >= 2900 && watch.ElapsedMilliseconds < 4300, "three-second kill deadline");
            File.Delete(output);
            var crash = new ProcessStartInfo(typeof(TestHarness).Assembly.Location, ActionRunner.Quote(TestHarness.Sandbox) + " failed-child");
            TestHarness.Require(!ProbeClient.Run(crash, output, 3000).Live, "child exit without output falls back");
        }

        private static void CheckResident()
        {
            using (var client = new ProbeClient(TestHarness.Shipped))
            {
                int resident = 0;
                foreach (var scene in new[] { MenuScene.AllFiles, MenuScene.Folders })
                {
                    ProbeOutcome result = client.Read(scene);
                    TestHarness.Require(result.Live && result.Result.Items.Count > 2, "shipping shell probe returns actual " + scene +
                        " menu: " + result.Message);
                    TestHarness.Require(result.Result.Items.Any(i => i.Verb == "delete" && i.Mnemonic.Length == 1) &&
                        result.Result.Items.Select(i => i.Position).SequenceEqual(result.Result.Items.Select(i => i.Position).OrderBy(n => n)),
                        "shell command offsets yield system verbs and localized mnemonics in menu order");
                    if (scene == MenuScene.AllFiles)
                    {
                        resident = client.WorkerId;
                        AtomicJson.Save(Path.Combine(TestHarness.Sandbox, "real-menu.json"), result.Result);
                        TestHarness.Require(result.Result.Items.Any(i => i.IsSeparator && !i.IsSubMenu &&
                            i.RawText == "" && i.Verb == ""), "shipping HMENU preserves real separators in position");
                        TestHarness.Require(result.Result.Items.Any(i => i.Verb == "LoomFixture" && i.Mnemonic == "F"),
                            "shipping probe sees a verb registered only in the private classes hive");
                    }
                }
                foreach (string preset in new[] { "png", "zip" })
                {
                    var watch = Stopwatch.StartNew();
                    var outcome = client.Read(ProbeTarget.Preset(preset));
                    TestHarness.Require(outcome.Live && client.WorkerId == resident,
                        preset + " reused the same STA worker (" + watch.ElapsedMilliseconds + " ms)");
                }
                using (var failed = Process.GetProcessById(resident))
                {
                    failed.Kill();
                    failed.WaitForExit();
                }
                TestHarness.Require(client.Read(MenuScene.Folders).Live && client.WorkerId != resident,
                    "next request recovers after the resident worker crashes");
                TestHarness.Require(client.Read(ProbeTarget.Preset("png"), true, 0).Message.Contains("超时") &&
                    client.WorkerId == 0 && client.Read(MenuScene.AllFiles).Live, "request deadline retires the worker and recovers");
                using (var last = Process.GetProcessById(client.WorkerId))
                {
                    if (last.Handle == IntPtr.Zero)
                        throw new InvalidOperationException("Missing worker handle");
                    client.Dispose();
                    TestHarness.Require(last.HasExited && last.ExitCode == 0, "Dispose closes stdin and joins the resident worker");
                }
            }
        }

        internal const string FixtureId = "{C3828270-7C81-4BC8-9122-05EDCEEA9C38}";

        internal static int AttributeFixture(string path)
        {
            // Process-local COM class factories allow activation without
            // registering a test extension with the user's Explorer.
            var assembly = System.Reflection.Assembly.LoadFrom(Path.Combine(TestHarness.Sandbox, "Fixture Vendor.dll"));
            var services = new RegistrationServices();
            int token = services.RegisterTypeForComClients(assembly.GetType("MenuFixture.Extension"),
                RegistrationClassContext.InProcessServer, RegistrationConnectionType.MultipleUse);
            try
            {
                return HandlerAttribution.Worker(new[] { "--probe-handler", path, ".png", FixtureId });
            }
            finally
            {
                services.UnregisterTypeForComClients(token);
            }
        }

        private static void CheckAttribution(string sample)
        {
            var start = new ProcessStartInfo(typeof(TestHarness).Assembly.Location,
                ActionRunner.Quote(TestHarness.Sandbox) + " attribute-fixture " + ActionRunner.Quote(sample))
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (Process child = Process.Start(start))
            {
                var output = child.StandardOutput.ReadToEndAsync();
                if (!child.WaitForExit(5000))
                {
                    child.Kill();
                    child.WaitForExit();
                    throw new TimeoutException("Fixture worker did not return.");
                }
                if (child.ExitCode != 0)
                    throw new InvalidOperationException("Fixture worker exited with " + child.ExitCode);
                var result = new JavaScriptSerializer().Deserialize<ProbeAttribution>(output.Result);
                TestHarness.Require(result != null && result.Clsid == FixtureId &&
                    result.Labels.SequenceEqual(new[] { "归因测试一", "归因测试二" }),
                    "production worker activates isolated COM extension and captures two localized HMENU labels");
            }
        }

        private static ProbeResult Stdout(MenuScene scene, string target)
        {
            var stdout = new ProcessStartInfo(TestHarness.Shipped, "--probe " + scene + " " + ActionRunner.Quote(target))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            };
            using (Process child = Process.Start(stdout))
            {
                var reading = child.StandardOutput.ReadToEndAsync();
                if (!child.WaitForExit(3000))
                {
                    child.Kill();
                    child.WaitForExit();
                    throw new TimeoutException("stdout probe exceeded deadline");
                }
                var json = new JavaScriptSerializer().Deserialize<ProbeResult>(reading.Result);
                if (json == null || child.ExitCode != (json.Error == null ? 0 : 1))
                    throw new InvalidDataException("Unstructured probe failure in " + scene);
                return json;
            }
        }
    }
}
