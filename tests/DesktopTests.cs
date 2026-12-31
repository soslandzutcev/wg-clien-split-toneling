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
            var size = new Size(490, 620);
            ((System.Windows.Controls.DockPanel)root).Background = view.Window.Background;
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var target = new RenderTargetBitmap(490, 620, 96, 96, PixelFormats.Pbgra32);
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
            Snapshot(view, "welcome");
            view.List.Items.Add(profile);
            view.List.SelectedIndex = 0;
            view.Paint(profile, new Status(), null);
            Assert(view.Power.IsEnabled && view.Remove.Visibility == Visibility.Visible, "Profile actions");
            view.Paint(profile, new Status { State = "on" }, null);
            Assert(view.Find<TextBlock>("Headline").Text == "Tunnel active", "Unverified peer");
            Assert(!view.List.IsEnabled && !view.Import.IsEnabled, "Session locked");
            var now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            view.Paint(profile, new Status { State = "on", Handshake = now }, null);
            Assert(view.Find<TextBlock>("Headline").Text == "Connected", "Recent handshake");
            Snapshot(view, "connected");
            view.Navigate(true);
            Assert(view.Find<StackPanel>("Preferences").Visibility == Visibility.Visible, "Settings");
            Snapshot(view, "settings");
            TrayTests(profile);
            app.Shutdown();
        }
    }
}
