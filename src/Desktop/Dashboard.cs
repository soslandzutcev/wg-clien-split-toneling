using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WGSplit
{
    internal sealed partial class Dashboard
    {
        public readonly Window Window;
        public readonly ComboBox List;
        public readonly Button Power, Import, Remove;
        public bool InSettings;
        public bool UpdateAvailable;
        bool expanded;
        bool shortWindow;
        bool? hadProfile;

        internal void FitDetails(double workHeight)
        {
            shortWindow = workHeight < 730;
            foreach (var child in Find<StackPanel>("Details").Children)
            {
                var card = child as Border;
                if (card == null) continue;
                if (shortWindow)
                {
                    card.Padding = new Thickness(16, 6, 16, 6);
                    card.Margin = new Thickness(0, 5, 0, 0);
                }
                else
                {
                    card.ClearValue(Border.PaddingProperty);
                    card.ClearValue(FrameworkElement.MarginProperty);
                }
            }
            Expand(expanded);
        }

        public void Expand(bool show)
        {
            expanded = show;
            bool tight = shortWindow && show;
            Find<DockPanel>("Header").Height = tight ? 54 : show ? 60 : 76;
            Find<Grid>("StatusPanel").Height = tight ? 140 : show ? 152 : 181;
            Find<TextBlock>("Caption").Margin = new Thickness(0, 3, 0, show ? 9 : 17);
            Find<DockPanel>("Summary").Margin = new Thickness(4, show ? 5 : 12, 0, 0);
            Find<StackPanel>("Details").Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("DetailsLabel").Text = show ? "Hide details" : "Show details";
            Find<TextBlock>("Chevron").Text = show ? "\uE70E" : "\uE70D";
        }
        public readonly CountryEditor Editor;

        public T Find<T>(string name) where T : class
        {
            var control = (T)Window.FindName(name);
            return control;
        }

        public Dashboard()
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            Find<TextBlock>("AppVersion").Text = "WG Split " + typeof(App).Assembly.GetName().Version.ToString(3) +
                "  ·  Windows x64  ·  WireGuard / TUN";
            Window.MaxHeight = SystemParameters.WorkArea.Height;
            FitDetails(Window.MaxHeight);
            Window.SizeChanged += delegate {
                var area = SystemParameters.WorkArea;
                if (Window.Top >= area.Top && Window.Top <= area.Bottom && Window.Top + Window.ActualHeight > area.Bottom)
                    Window.Top = Math.Max(area.Top, area.Bottom - Window.ActualHeight);
            };
            Find<Button>("DetailsToggle").Click += delegate { Expand(!expanded); };
            List = Find<ComboBox>("Profiles");
            Power = Find<Button>("Toggle");
            Import = Find<Button>("Import");
            Remove = Find<Button>("Remove");
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Emblem.png"))
            {
                var image = System.Windows.Media.Imaging.BitmapFrame.Create(stream,
                    System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                Window.Icon = image;
                Find<Image>("Emblem").Source = image;
            }
            Editor = new CountryEditor(this);
            Find<Button>("Settings").Click += delegate { Navigate(!InSettings); };
            Find<Button>("EditRoutes").Click += delegate { Editor.Open((Profile)List.SelectedItem); };
            Find<Button>("SettingsRoutes").Click += delegate { Editor.Open((Profile)List.SelectedItem); };
            var canvas = Find<Canvas>("Terrain");
            var stroke = new SolidColorBrush(Color.FromArgb(84, 255, 156, 142));
            for (int i = 0; i < 16; i++)
            {
                var curve = new System.Windows.Shapes.Path {
                    Data = Geometry.Parse("M 15,83 H 58 C 102,83 91,38 135,38 H 180 M 58,83 C 102,83 91,128 135,128 H 180"),
                    Stroke = stroke, StrokeThickness = 1.1,
                    RenderTransform = new TranslateTransform(0, 37.5 - i * 5)
                };
                canvas.Children.Add(curve);
            }
        }

        public void ProfileAdded(Profile profile, Status state)
        {
            if (!state.Active) List.SelectedItem = profile;
            Expand(true);
        }

        public void ShowManual()
        {
            if (Find<StackPanel>("ManualPage").Visibility == Visibility.Visible) return;
            Navigate(true);
            Find<StackPanel>("Preferences").Visibility = Visibility.Collapsed;
            Find<StackPanel>("ManualPage").Visibility = Visibility.Visible;
            Find<TextBox>("NewName").Focus();
        }

        public void ShowEditor()
        {
            Navigate(true);
            Find<StackPanel>("Preferences").Visibility = Visibility.Collapsed;
            Find<StackPanel>("Editor").Visibility = Visibility.Visible;
        }

        public void Navigate(bool settings)
        {
            InSettings = settings;
            Find<Border>("UpdateDot").Visibility = UpdateAvailable && !settings ? Visibility.Visible : Visibility.Collapsed;
            Find<ScrollViewer>("Page").ScrollToHome();
            Find<StackPanel>("ManualPage").Visibility = Visibility.Collapsed;
            Find<TextBox>("NewName").Clear();
            Find<TextBox>("NewConfig").Clear();
            Find<TextBlock>("Validation").Text = "";
            Find<StackPanel>("Editor").Visibility = Visibility.Collapsed;
            Find<StackPanel>("Dashboard").Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
            Find<StackPanel>("Preferences").Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("NavLabel").Text = settings ? "Back" : "Settings";
        }

        public void Paint(Profile p, Status state, string pending)
        {
            if (hadProfile != (p != null))
            {
                hadProfile = p != null;
                Expand(p == null);
            }
            Find<TextBlock>("CurrentProfile").Text = p == null ? "Add a VPN profile" : p.Name;
            PaintTraffic(p, state);
            bool active = state.Active;
            bool busy = pending != null;
            bool ready = state.State == "off";
            bool missing = state.State == "missing";
            string title = "Disconnected", subtitle = "Choose a profile to get started.";
            string action = active ? "Disconnect" : "Connect";
            string note = p == null ? "Import a file or add an IPv4 profile manually." :
                p.Full ? "Full IPv4 tunnel  ·  LAN direct  ·  External IPv6 blocked" :
                "LAN direct  ·  Other traffic outside profile routes bypasses the VPN.";
            bool routed = p != null && p.Direct != null;
            string summary = routed && p != null && p.Direct != null ? CountryRules.Read(p.Direct).Summary() : "Profile routes";
            if (routed) note = "Country rules   ·   LAN direct   ·   External IPv6 blocked";
            Find<TextBlock>("PolicySummary").Text = p == null ? "Choose a profile first" : summary;
            bool editable = !busy && !active && p != null;
            Find<Button>("EditRoutes").IsEnabled = editable;
            Find<Button>("SettingsRoutes").IsEnabled = editable;
            if ((busy || active) && Find<StackPanel>("Editor").Visibility == Visibility.Visible) Navigate(false);
            Find<TextBlock>("Badge").Text = "WIREGUARD   /   TUN   /   IPv4";
            var report = Find<TextBox>("Diagnostics");
            string diagnostics = state.Diagnostics ?? (string.IsNullOrEmpty(state.Error) ? "Connect a profile to run the startup check." : state.Error);
            if (report.Text != diagnostics) report.Text = diagnostics;
            if (state.State == "on" && state.Routed)
            {
                title = "TUN active";
                subtitle = "Peer not verified.";
                if (state.DnsCheck == "checking") subtitle = "Checking VPN DNS…";
                else if (state.DnsCheck == "verified") subtitle = "VPN DNS replied at startup.";
                else if (state.DnsCheck != null && state.DnsCheck != "skipped")
                {
                    title = "Check VPN";
                    subtitle = "See Settings for diagnostics.";
                }
                note = (state.CountersUnavailable ? "Traffic counters unavailable" : "VPN + Direct traffic") + "   ·   " + (p != null && p.Full ? "External IPv6 blocked" : "Profile routes only");
            }
            else if (state.State == "on")
            {
                title = "Tunnel active";
                subtitle = "Waiting for a peer handshake.";
                if (state.Handshake > 0)
                {
                    var last = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(state.Handshake);
                    title = state.Connected ? "Connected" : "Tunnel active";
                    subtitle = "Last handshake at " + last.ToLocalTime().ToString("HH:mm:ss");
                }
            }
            else if (state.State == "failed") { title = "Tunnel stopped"; subtitle = "Disconnect to clear this session."; }
            else if (state.State == "pending") { title = "Starting tunnel"; subtitle = "Waiting for WireGuard."; }
            else if (state.State == "unknown") { title = "Status unavailable"; subtitle = "Check the WG Split service."; note = state.Error; }
            else if (state.State == "checking") { title = "Checking status"; subtitle = "Contacting the local service…"; }
            else if (missing) { title = "Repair required"; subtitle = "TUN engine is missing."; action = "Get WG Split"; }
            else if (p != null) subtitle = "Ready to connect.";
            if (busy) { title = pending; subtitle = "Applying network settings…"; }
            Find<TextBlock>("Headline").Text = title;
            Find<TextBlock>("Caption").Text = subtitle;
            Find<TextBlock>("ActionText").Text = action;
            Find<Ellipse>("Dot").Fill = new SolidColorBrush(state.Connected ? Color.FromRgb(112,236,163) : Color.FromRgb(255,186,152));
            Find<TextBlock>("Endpoint").Text = p == null ? "—" : p.Endpoint;
            Find<TextBlock>("Address").Text = p == null ? "—" : p.Addresses;
            Find<TextBlock>("Routes").Text = p == null ? "—" : p.Routes;
            Find<TextBlock>("Dns").Text = p == null ? "—" : p.Dns;
            Find<TextBlock>("Note").Text = note;
            Find<TextBlock>("Empty").Visibility = p == null ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("Empty").Text = active ? "Active profile unavailable" : "No profiles yet";
            List.IsEnabled = !busy && !active && List.Items.Count > 0;
            Import.IsEnabled = !busy;
            Find<Button>("Manual").IsEnabled = Import.IsEnabled;
            Find<Button>("SaveProfile").IsEnabled = Import.IsEnabled;
            Remove.Visibility = List.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Remove.IsEnabled = !busy && (ready || missing || active);
            Remove.ToolTip = active && List.Items.Count > 1 ? "Choose a profile to remove" : "Remove this VPN profile";
            Power.IsEnabled = !busy && (missing || active || (ready && p != null));
        }
    }
}
