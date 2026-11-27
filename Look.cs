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
        private static readonly string[] Roles = { "Page", "Rail", "Surface", "Ink", "Quiet", "Line", "Accent", "Selected",
            "Danger", "Success", "ConflictSurface", "SelectedConflict", "UniqueSurface" };
        private static readonly string[] Light = { "#F5F7F5", "#EAF0EC", "#FFFFFF", "#162D28", "#52665D", "#CDD8D1",
            "#22634C", "#D3E8D8", "#A83432", "#276748", "#FCEDEB", "#F7D6D0", "#E9F3EC" };
        private static readonly string[] Dark = { "#16221F", "#11201C", "#20312B", "#E9F3EB", "#AEC1B5", "#40564A",
            "#A4DAB2", "#304C3D", "#FFAAA5", "#98DEB2", "#452C2C", "#593332", "#263C31" };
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

        internal static Grid ElevatedCard(UIElement content)
        {
            Grid grid = new Grid();
            Border shadow = new Border { CornerRadius = new CornerRadius(10), Effect = Shadow, IsHitTestVisible = false };
            shadow.SetResourceReference(Border.BackgroundProperty, "Surface");
            Border card = new Border
            {
                Child = content,
                CornerRadius = shadow.CornerRadius,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(24)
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
