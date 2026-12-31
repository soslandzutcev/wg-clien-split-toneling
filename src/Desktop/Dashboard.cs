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
    internal sealed class Dashboard
    {
        public readonly Window Window;
        public readonly ComboBox List;
        public readonly Button Power, Import, Remove;
        public bool InSettings;

        public T Find<T>(string name) where T : class
        {
            var control = (T)Window.FindName(name);
            return control;
        }

        public Dashboard()
        {
            using (Stream xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            List = Find<ComboBox>("Profiles");
            Power = Find<Button>("Toggle");
            Import = Find<Button>("Import");
            Remove = Find<Button>("Remove");
            Find<Button>("Settings").Click += delegate { Navigate(!InSettings); };
            var canvas = Find<Canvas>("Terrain");
            var stroke = new SolidColorBrush(Color.FromArgb(95, 78, 195, 188));
            for (int i = 0; i < 21; i++)
            {
                var curve = new System.Windows.Shapes.Path {
                    Data = Geometry.Parse("M 190,198 C 375,175 220,58 369,70 S 472,32 490,-55"),
                    Stroke = stroke, StrokeThickness = 1.1,
                    RenderTransform = new TranslateTransform(i * 5, 47 - i * 6)
                };
                canvas.Children.Add(curve);
            }
        }

        public void Navigate(bool settings)
        {
            InSettings = settings;
            Find<StackPanel>("Dashboard").Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
            Find<StackPanel>("Preferences").Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("NavLabel").Text = settings ? "Back" : "Settings";
        }

        public void Paint(Profile p, Status state, string pending)
        {
            bool active = state.Active;
            bool busy = pending != null;
            bool ready = state.State == "off";
            bool missing = state.State == "missing";
            string title = "Disconnected", subtitle = "Choose a profile to get started.";
            string action = active ? "Disconnect" : "Connect";
            string note = p == null ? "Import a WireGuard client file with one IPv4 peer." :
                p.Full ? "Full IPv4 tunnel  ·  Routes are defined by the profile." :
                "Split routes  ·  Other traffic, including IPv6, may go outside the VPN.";
            bool routed = active ? state.Routed : p != null && p.Direct != null;
            if (routed) note = "Direct: RU IPv4 + .ru   ·   VPN: other IPv4   ·   Block: IPv6";
            Find<TextBlock>("PolicySummary").Text = p == null ? "Select a profile first" :
                p.Name + "  ·  " + (routed ? RoutingPolicy.Label : "Profile routes");
            Find<Button>("LoadRoutes").IsEnabled = !busy && !active && p != null;
            Find<Button>("ClearRoutes").IsEnabled = !busy && !active && routed;
            if (state.State == "on")
            {
                title = "Tunnel active";
                subtitle = "Waiting for a peer handshake.";
                if (state.Handshake > 0)
                {
                    var last = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(state.Handshake);
                    title = (DateTime.UtcNow - last).TotalMinutes < 3 ? "Connected" : "Tunnel active";
                    subtitle = "Last handshake at " + last.ToLocalTime().ToString("HH:mm:ss");
                }
            }
            else if (state.State == "failed") { title = "Tunnel stopped"; subtitle = "Disconnect to clear this session."; }
            else if (state.State == "pending") { title = "Starting tunnel"; subtitle = "Waiting for WireGuard."; }
            else if (state.State == "unknown") { title = "Status unavailable"; subtitle = "Check the WG Split service."; note = state.Error; }
            else if (state.State == "checking") { title = "Checking status"; subtitle = "Contacting the local service…"; }
            else if (missing) { title = "Setup required"; subtitle = "Install WireGuard for Windows first."; action = "Get WireGuard"; }
            else if (p != null) subtitle = "Ready to connect.";
            if (busy) { title = pending; subtitle = "Applying network settings…"; }
            Find<TextBlock>("Headline").Text = title;
            Find<TextBlock>("Caption").Text = subtitle;
            Find<TextBlock>("ActionText").Text = action;
            Find<Ellipse>("Dot").Fill = new SolidColorBrush(state.State == "on" ? Color.FromRgb(101,229,197) : Color.FromRgb(169,189,207));
            Find<TextBlock>("Endpoint").Text = p == null ? "—" : p.Endpoint;
            Find<TextBlock>("Address").Text = p == null ? "—" : p.Addresses;
            Find<TextBlock>("Routes").Text = p == null ? "—" : p.Routes;
            Find<TextBlock>("Dns").Text = p == null ? "—" : p.Dns;
            Find<TextBlock>("Note").Text = note;
            Find<TextBlock>("Empty").Visibility = p == null ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("Empty").Text = active ? "Active profile unavailable" : "No profiles yet";
            List.IsEnabled = !busy && !active && List.Items.Count > 0;
            Import.IsEnabled = !busy && !active;
            Remove.Visibility = p != null && !active ? Visibility.Visible : Visibility.Collapsed;
            Remove.IsEnabled = !busy && (ready || missing);
            Power.IsEnabled = !busy && (missing || active || (ready && p != null));
        }
    }
}
