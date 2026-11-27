using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Interop;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class Look : IDisposable
    {
        private static readonly string[] Roles = { "Page", "Rail", "Surface", "SurfaceSubtle", "Ink", "Quiet", "Muted", "Line", "Separator",
            "Accent", "Selected", "Success", "UniqueSurface", "Danger", "ConflictSurface", "SelectedConflict", "Amber", "AmberSurface" };
        private static readonly string[] Light = { "#F6F7F9", "#EFEFF3", "#FFFFFF", "#F3F4F6", "#111827", "#6B7280", "#9CA3AF", "#E5E7EB", "#ECEEF2",
            "#2563EB", "#EFF6FF", "#16A34A", "#ECFDF5", "#DC2626", "#FEF2F2", "#FEE2E2", "#D97706", "#FFFBEB" };
        private static readonly string[] Dark = { "#0F1115", "#13161C", "#181C24", "#212632", "#F3F4F6", "#9CA3AF", "#6B7280", "#272D3B", "#242936",
            "#60A5FA", "#1C2A44", "#4ADE80", "#132A1E", "#F87171", "#30191C", "#431F24", "#FBBF24", "#2E2412" };
        private static readonly Dictionary<string, SolidColorBrush> BrushesByColor = new Dictionary<string, SolidColorBrush>();
        private static readonly Dictionary<string, Geometry> Icons = new Dictionary<string, Geometry>();
        private static readonly DropShadowEffect Shadow;
        private readonly Application app;
        private readonly IRegistryGateway registry;
        internal string Mode
        {
            get; private set;
        }
        internal bool IsDark
        {
            get; private set;
        }

        static Look()
        {
            AddIcon("overview", "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z");
            AddIcon("actions", "M13,2 L4,14 H11 L10,22 L21,9 H14 Z");
            AddIcon("keys", "M2,5 H22 V19 H2 Z M4,7 V17 H20 V7 Z M6,9 H9 V11 H6 Z M11,9 H14 V11 H11 Z M16,9 H18 V11 H16 Z M7,13 H17 V15 H7 Z");
            AddIcon("snapshot", "M3,5 H8 L10,3 H15 L17,5 H21 V20 H3 Z M5,8 V18 H19 V8 Z M9,10 H15 V16 H9 Z");
            AddIcon("history", "M11,3 H14 V11 L19,14 L17,17 L11,13 Z M3,5 H6 V19 H20 V22 H3 Z");
            Shadow = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.12 };
            Shadow.Freeze();
        }

        private static void AddIcon(string key, string data)
        {
            Geometry geometry = Geometry.Parse(data);
            geometry.Freeze();
            Icons.Add(key, geometry);
        }

        internal Look(Application app, string mode, IRegistryGateway source = null)
        {
            this.app = app;
            registry = source ?? WindowsRegistryGateway.ForSession();
            using (Stream input = typeof(Look).Assembly.GetManifestResourceStream("RightLoom.Theme.xaml"))
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(input));
            Apply(mode);
            SystemEvents.UserPreferenceChanged += PreferenceChanged;
        }

        private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (!app.Dispatcher.HasShutdownStarted)
                app.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (Mode == "system")
                        Apply(Mode);
                }));
        }

        internal void Apply(string mode)
        {
            Mode = mode;
            RegistryData preference = mode == "system" ? registry.Read(false, WindowsRegistryGateway.Theme, "AppsUseLightTheme") : null;
            IsDark = mode == "dark" || (preference != null && Object.Equals(preference.Decode(), 0));
            string[] colors = IsDark ? Dark : Light;
            for (int i = 0; i < Roles.Length; ++i)
            {
                SolidColorBrush brush;
                if (!BrushesByColor.TryGetValue(colors[i], out brush))
                {
                    brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
                    brush.Freeze();
                    BrushesByColor.Add(colors[i], brush);
                }
                app.Resources[Roles[i]] = brush;
            }
            foreach (Window window in app.Windows)
            {
                IntPtr handle = new WindowInteropHelper(window).Handle;
                if (handle != IntPtr.Zero)
                    NativeMethods.Frame(handle, IsDark);
            }
        }

        internal void Frame(Window window)
        {
            window.SetResourceReference(Window.StyleProperty, "ShellWindow");
            window.SourceInitialized += delegate
            {
                NativeMethods.Frame(new WindowInteropHelper(window).Handle, IsDark);
            };
        }

        internal static System.Windows.Shapes.Path Icon(string key)
        {
            System.Windows.Shapes.Path icon = new System.Windows.Shapes.Path
            {
                Data = Icons[key],
                Stretch = Stretch.Uniform,
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 12, 0)
            };
            icon.SetResourceReference(System.Windows.Shapes.Path.FillProperty, "Accent");
            return icon;
        }

        internal static Grid ElevatedCard(UIElement content, double padding = 18)
        {
            Grid grid = new Grid();
            Border shadow = new Border { CornerRadius = new CornerRadius(10), Effect = Shadow, IsHitTestVisible = false };
            shadow.SetResourceReference(Border.BackgroundProperty, "Surface");
            Border card = new Border
            {
                Child = content,
                CornerRadius = shadow.CornerRadius,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(padding)
            };
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            grid.Children.Add(shadow);
            grid.Children.Add(card);
            return grid;
        }

        internal static TextBlock Text(string text, double size, string role)
        {
            TextBlock block = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, role);
            return block;
        }

        internal static Button ButtonFor(string text, Action click)
        {
            Button button = new Button { Content = text, Margin = new Thickness(0, 2, 5, 2) };
            button.Click += delegate
            {
                click();
            };
            return button;
        }

        internal static Border Surface(UIElement child, string role, Thickness border)
        {
            Border frame = new Border { Child = child, BorderThickness = border };
            frame.SetResourceReference(Border.BackgroundProperty, role);
            frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            return frame;
        }

        public void Dispose()
        {
            SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        }
    }
}
