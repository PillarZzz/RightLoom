using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class ProbeAttribution
    {
        public string Clsid { get; set; }
        public string[] Labels { get; set; }
    }

    internal static class HandlerAttribution
    {
        // Keep the complete shell menu in the coordinator. A native fault in an
        // individual handler can then destroy only that handler's worker process.
        internal static bool Eligible(MenuEntry entry)
        {
            if (!entry.IsCom || !entry.Active || entry.Com.Id == null || entry.Vendor.Unreadable)
                return false;
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string path = (entry.Com.Implementation ?? entry.Com.Server).Path;
            if (String.IsNullOrEmpty(path))
                return true;
            try
            {
                string full = Path.GetFullPath(path);
                return entry.Com.VendorName != "Microsoft" ||
                    !full.StartsWith(windows.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
            catch (PathTooLongException) { return false; }
        }

        internal static void Collect(ProbeTarget target, ProbeResult result, HandlerHints hints)
        {
            try
            {
                var scanner = new FileTypeScanner(WindowsRegistryGateway.ForSession());
                var labels = new HashSet<string>(result.Items.Where(i => !i.IsSeparator && String.IsNullOrEmpty(i.Verb)
                    && i.OwnerClsid == null && !LiveMenuBuilder.IsSystemItem(i)).Select(i => i.DisplayName)
                    .Where(s => !String.IsNullOrWhiteSpace(s)), StringComparer.CurrentCultureIgnoreCase);
                if (labels.Count == 0)
                    return;
                var candidates = scanner.ForTarget(target, true).Entries.Where(Eligible).ToList();
                string scope = scanner.ClassFor(target);
                (hints ?? new HandlerHints()).Collect(candidates, labels, result, id => Query(target.CustomPath, scope, id));
            }
            catch (Exception)
            {
                // Registry access may be revoked after the complete menu was captured.
            }
        }

        private static ProbeAttribution Query(string path, string scope, string id)
        {
            try
            {
                var start = new ProcessStartInfo(typeof(App).Assembly.Location, "--probe-handler " +
                    ActionRunner.Quote(path) + " " + ActionRunner.Quote(scope) + " " + ActionRunner.Quote(id))
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
                };
                using (Process child = Process.Start(start))
                using (var reader = child.StandardOutput)
                {
                    var output = reader.ReadToEndAsync();
                    if (!child.WaitForExit(1500))
                    {
                        child.Kill();
                        child.WaitForExit();
                        return null;
                    }
                    if (child.ExitCode != 0)
                        return null;
                    var attribution = new JavaScriptSerializer().Deserialize<ProbeAttribution>(output.GetAwaiter().GetResult());
                    return attribution != null && attribution.Clsid == id && attribution.Labels != null ? attribution : null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static int Worker(string[] args)
        {
            Guid clsid;
            if (args.Length != 4 || !Guid.TryParseExact(args[3], "B", out clsid))
                return 2;
            // The outer client can also time out and terminate the coordinator.
            using (var deadline = new Timer(s => Environment.Exit(1), null, 2000, Timeout.Infinite))
            return MenuProbe.InApartment(delegate
            {
                using (RegistryKey key = WindowsRegistryGateway.ForSession().OpenAssociation(args[2]))
                {
                    ProbeAttribution attribution = Read(args[1], clsid, key);
                    using (var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
                        writer.WriteLine(new JavaScriptSerializer().Serialize(attribution));
                }
                return 0;
            });
        }

        private static ProbeAttribution Read(string path, Guid clsid, RegistryKey key)
        {
            IntPtr pidl = IntPtr.Zero;
            IntPtr parent = IntPtr.Zero;
            IShellFolder folder = null;
            IntPtr instance = IntPtr.Zero;
            IntPtr context = IntPtr.Zero;
            IntPtr data = IntPtr.Zero;
            Guid folderId = typeof(IShellFolder).GUID;
            Guid initId = typeof(IShellExtInit).GUID;
            Guid dataId = typeof(IDataObject).GUID;
            Guid menuId = typeof(IContextMenu).GUID;
            try
            {
                Marshal.ThrowExceptionForHR(ShellMenuNative.SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, IntPtr.Zero));
                IntPtr child;
                Marshal.ThrowExceptionForHR(ShellMenuNative.SHBindToParent(pidl, ref folderId, out folder, out child));
                Marshal.ThrowExceptionForHR(folder.GetUIObjectOf(IntPtr.Zero, 1, ref child, ref dataId, IntPtr.Zero, out data));
                parent = ShellMenuNative.CloneParent(pidl);
                Marshal.ThrowExceptionForHR(ShellMenuNative.CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref initId, out instance));
                var initialize = (ShellMenuNative.InitializeHandler)ShellMenuNative.FirstInterfaceMethod(instance, typeof(ShellMenuNative.InitializeHandler));
                Marshal.ThrowExceptionForHR(initialize(instance, parent, data, key == null ? IntPtr.Zero : key.Handle.DangerousGetHandle()));
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(instance, ref menuId, out context));
                var populate = (ShellMenuNative.QueryHandlerMenu)ShellMenuNative.FirstInterfaceMethod(context, typeof(ShellMenuNative.QueryHandlerMenu));
                string[] labels = MenuProbe.Read(menu => populate(context, menu, 0, 1, 0x7fff, 0), readIcons: false).Items
                    .Where(i => !i.IsSeparator && !String.IsNullOrWhiteSpace(i.DisplayName))
                    .Select(i => i.DisplayName).ToArray();
                return labels.Length == 0 ? null : new ProbeAttribution { Clsid = clsid.ToString("B").ToUpperInvariant(), Labels = labels };
            }
            finally
            {
                if (context != IntPtr.Zero)
                    Marshal.Release(context);
                if (instance != IntPtr.Zero)
                    Marshal.Release(instance);
                if (data != IntPtr.Zero)
                    Marshal.Release(data);
                if (folder != null)
                    Marshal.ReleaseComObject(folder);
                if (parent != IntPtr.Zero)
                    ShellMenuNative.ILFree(parent);
                Marshal.FreeCoTaskMem(pidl);
            }
        }
    }
}
