using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WGSplit
{
    internal static partial class Tests
    {
        static void Snapshot(Dashboard view, string name)
        {
            var root = (FrameworkElement)view.Window.Content;
            var size = new Size(526, 704);
            ((System.Windows.Controls.DockPanel)root).Background = view.Window.Background;
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var target = new RenderTargetBitmap(526, 704, 96, 96, PixelFormats.Pbgra32);
            target.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name + ".png")))
                encoder.Save(file);
        }

        static partial void DesktopTests(Profile profile)
        {
            var app = new Application();
            var view = new Dashboard();
            view.Paint(null, new Status(), null);
            Assert(!view.Power.IsEnabled && view.Import.IsEnabled, "Empty state");
            Assert(view.Find<StackPanel>("Details").Visibility == Visibility.Visible, "First profile expanded");
            Snapshot(view, "welcome");
            view.ShowManual();
            Snapshot(view, "manual");
            view.Find<TextBox>("NewConfig").Text = "draft";
            view.Navigate(false);
            Assert(view.Find<TextBox>("NewConfig").Text.Length == 0, "Manual draft cleared");
            var manual = App.ManualProfile("  Home  ", profile.Config);
            Assert(manual.Id != Guid.Empty && manual.Name == "Home" && manual.Config == profile.Config, "Manual profile");
            try { App.ManualProfile(" ", profile.Config); throw new Exception("Blank name accepted"); }
            catch (InvalidDataException) { count++; }
            try { App.ManualProfile("Test", "[Peer]"); throw new Exception("Incomplete peer accepted"); }
            catch (InvalidDataException) { count++; }
            view.List.Items.Add(profile);
            view.List.SelectedIndex = 0;
            view.Paint(profile, new Status(), null);
            Assert(view.Power.IsEnabled && view.Remove.Visibility == Visibility.Visible, "Profile actions");
            Assert(view.Find<StackPanel>("Details").Visibility == Visibility.Collapsed, "Compact dashboard");
            var content = (FrameworkElement)view.Window.Content;
            content.Measure(new Size(526, double.PositiveInfinity));
            Assert(content.DesiredSize.Height < 350, "Compact window height");
            Snapshot(view, "compact");
            view.Find<Button>("DetailsToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(view.Find<StackPanel>("Details").Visibility == Visibility.Visible, "Expand details");
            view.Editor.Open(profile);
            var picker = view.Find<ComboBox>("Country");
            var search = view.Find<TextBox>("Search");
            search.Text = "герман";
            Assert(picker.SelectedItem == Country.All["DE"], "Russian name search");
            search.Text = "zzzzzz";
            Assert(!view.Find<Button>("AddRule").IsEnabled, "Search no results");
            search.Text = "ru";
            Assert(picker.SelectedItem == Country.All["RU"], "ISO code search");
            view.Find<Button>("AddRule").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            search.Text = "Russia";
            Assert(picker.Items.Count == 0, "Already assigned country");
            search.Text = "Iceland";
            Assert(picker.SelectedItem == Country.All["IS"], "English name search");
            view.Find<ComboBox>("Action").SelectedIndex = 1;
            view.Find<Button>("AddRule").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.Editor.Apply += delegate(Profile p, string data) { p.Direct = data; };
            Assert(view.Find<StackPanel>("RuleRows").Children.Count == 2, "Two country rules");
            Snapshot(view, "countries");
            view.Find<Button>("SaveRules").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(profile.Direct == "countries/1|vpn|IS=vpn,RU=direct", "Country editor save");
            view.Navigate(false);
            view.Paint(profile, new Status { State = "on" }, null);
            Assert(view.Find<TextBlock>("Headline").Text == "Tunnel active", "Unverified peer");
            Assert(!view.List.IsEnabled && view.Import.IsEnabled && view.Find<Button>("Manual").IsEnabled &&
                view.Find<Button>("SaveProfile").IsEnabled, "Connected profile stays locked while adding profiles");
            view.List.Items.Add(manual);
            view.ProfileAdded(manual, new Status { State = "on" });
            Assert(view.List.SelectedItem == profile, "Keep active profile on import");
            view.Paint(profile, new Status { State = "on" }, "Switching");
            Assert(!view.Import.IsEnabled && !view.Find<Button>("SaveProfile").IsEnabled, "Wait for switch before saving");
            var now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            view.Paint(profile, new Status { State = "on", Routed = true, Received = 2048, Sent = 70 }, null);
            Assert(view.Find<TextBlock>("Headline").Text == "TUN active" &&
                view.Find<StackPanel>("SessionTraffic").Visibility == Visibility.Visible &&
                view.Find<TextBlock>("SessionRx").Text == "2.05 KB" && view.Find<TextBlock>("SessionTx").Text == "70 B" &&
                view.Find<TextBlock>("Note").Text.Contains("VPN + Direct"), "Combined counters without a handshake claim");
            view.Paint(profile, new Status { State = "on", Routed = true, CountersUnavailable = true }, null);
            Assert(view.Find<StackPanel>("SessionTraffic").Visibility == Visibility.Collapsed,
                "Hide session counters when Windows cannot read the adapter");
            view.Paint(profile, new Status { State = "on", Routed = true, DnsCheck = "timeout", Diagnostics = "No VPN DNS reply." }, null);
            Assert(view.Find<TextBlock>("Headline").Text == "Check VPN" &&
                view.Find<TextBox>("Diagnostics").Text == "No VPN DNS reply.", "Unreachable TUN peer warning");
            var onlineState = new Status { State = "on", Handshake = now,
                Received = 1234567890, Sent = 187500000,
                Usage = new Traffic { ProfileId = profile.Id.ToString("N"), TodayRx = 2100000000, TodayTx = 250000000,
                    MonthRx = 15340000000, MonthTx = 1410000000, TotalRx = 93780000000, TotalTx = 7800000000 } };
            view.Paint(profile, onlineState, null);
            Assert(view.Find<TextBlock>("SessionRx").Text == "1.23 GB" &&
                view.Find<TextBlock>("MonthTx").Text == "1.41 GB", "Session and profile traffic");
            view.Paint(manual, onlineState, null);
            Assert(view.Find<TextBlock>("TotalRx").Text == "—", "No history shown for another profile");
            view.Paint(profile, onlineState, null);
            Assert(view.Find<TextBlock>("Headline").Text == "Connected", "Recent handshake");
            Assert(view.Remove.IsEnabled && view.Remove.Visibility == Visibility.Visible, "Remove while connected");
            view.UpdateSpeed(new Status { State = "on", Received = onlineState.Received - 2450000, Sent = onlineState.Sent - 135000 }, 0);
            view.UpdateSpeed(onlineState, 1);
            Assert(view.Find<TextBlock>("RateRx").Text == "2.45 MB/s" &&
                view.Find<TextBlock>("RateTx").Text == "135 KB/s", "Session speed labels");
            view.FitDetails(800);
            content.Measure(new Size(526, double.PositiveInfinity));
            Console.WriteLine("Expanded dashboard height: {0} DIP", content.DesiredSize.Height);
            Assert(content.DesiredSize.Height <= 680, "Expanded dashboard fits a short work area");
            Snapshot(view, "connected");
            view.FitDetails(670);
            Snapshot(view, "connected-small");
            content.Measure(new Size(526, double.PositiveInfinity));
            Console.WriteLine("Short dashboard height: {0} DIP", content.DesiredSize.Height);
            Assert(content.DesiredSize.Height <= 620, "Compact spacing for high DPI work areas");
            view.FitDetails(800);
            view.Navigate(true);
            Assert(view.Find<StackPanel>("Preferences").Visibility == Visibility.Visible, "Settings");
            var updates = new UpdateDisplay(view);
            var installed = typeof(App).Assembly.GetName().Version;
            Assert(view.Find<TextBlock>("AppVersion").Text.StartsWith("WG Split " + installed.ToString(3) + " "),
                "Settings version matches the assembly");
            updates.Paint(installed, null, false, false, DateTime.UtcNow, "You're up to date.");
            Assert(updates.Find<Button>("GetUpdate").Visibility == Visibility.Collapsed &&
                updates.Find<Button>("CheckUpdates").IsEnabled, "Manual check without update");
            var newer = new Version(installed.Major, installed.Minor, installed.Build + 1);
            updates.Paint(installed, newer, false, false, DateTime.UtcNow, null);
            Assert(view.UpdateAvailable && view.Find<Border>("UpdateDot").Visibility == Visibility.Collapsed &&
                (string)updates.Find<Button>("GetUpdate").Content == "Download", "New version ready to download");
            Snapshot(view, "settings");
            view.Navigate(false);
            Assert(view.Find<Border>("UpdateDot").Visibility == Visibility.Visible, "Show availability on Settings");
            view.Navigate(true);
            Assert(view.Window.FindName("GetUpdate") == null && view.Find<Button>("OpenUpdates").IsEnabled,
                "Update actions belong to their own window");
            var panel = (StackPanel)updates.Window.Content;
            panel.Background = updates.Window.Background;
            panel.Measure(new Size(404, double.PositiveInfinity));
            panel.Arrange(new Rect(0, 0, 404, panel.DesiredSize.Height));
            panel.UpdateLayout();
            var preview = new RenderTargetBitmap(404, (int)Math.Ceiling(panel.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
            preview.Render(panel);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(preview));
            using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "updates.png"))) png.Save(file);
            updates.Paint(installed, newer, true, true, DateTime.UtcNow, "Verifying…");
            Assert(!updates.Find<Button>("CheckUpdates").IsEnabled && !updates.Find<Button>("GetUpdate").IsEnabled,
                "Prevent duplicate update operations");
            updates.Paint(installed, newer, true, false, DateTime.UtcNow, "SHA-256 verified. Ready to install.");
            Assert((string)updates.Find<Button>("GetUpdate").Content == "Install update", "Manual installation");
            using (var idle = App.LoadIcon("WGSplit.ico"))
            using (var online = App.LoadIcon("Connected.ico"))
            {
                Assert(idle.Width >= 16 && idle.Width == online.Width, "Both tray icons");
                using (var bitmap = online.ToBitmap()) bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tray.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            TrayTests(profile);
            app.Shutdown();
        }
    }
}
