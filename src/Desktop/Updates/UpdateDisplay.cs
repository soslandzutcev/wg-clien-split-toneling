using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace WGSplit
{
    internal sealed class UpdateDisplay
    {
        public readonly Window Window;
        readonly Dashboard dashboard;

        public T Find<T>(string name) where T : class
        {
            var control = (T)Window.FindName(name);
            return control;
        }

        public UpdateDisplay(Dashboard owner)
        {
            dashboard = owner;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Updates.xaml"))
                Window = (Window)XamlReader.Load(stream);
            Window.Resources.MergedDictionaries.Add(owner.Window.Resources);
            Window.Icon = owner.Window.Icon;
            Find<Image>("Logo").Source = Window.Icon;
            Find<Button>("CloseUpdates").Click += delegate { Window.Hide(); };
            Window.PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e) {
                if (e.Key == System.Windows.Input.Key.Escape) Window.Hide();
            };
            Window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                e.Cancel = true;
                Window.Hide();
            };
            owner.Find<Button>("OpenUpdates").Click += delegate {
                if (Window.IsVisible) { Window.Activate(); return; }
                Window.Owner = owner.Window;
                Window.ShowDialog();
            };
        }

        public void Paint(Version installed, Version available, bool downloaded, bool busy, DateTime last, string message)
        {
            bool newer = available != null && available > installed;
            var action = Find<Button>("GetUpdate");
            action.Visibility = newer ? Visibility.Visible : Visibility.Collapsed;
            action.Content = downloaded ? "Install update" : "Download";
            action.IsEnabled = !busy;
            Find<Button>("CheckUpdates").IsEnabled = !busy;
            Find<TextBlock>("InstalledVersion").Text = "WG Split " + installed.ToString(3) + " installed";
            Find<TextBlock>("UpdateTitle").Text = newer ? "Version " + available + " available" : "Stable releases";
            var details = Find<TextBlock>("UpdateDetails");
            details.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
            details.Text = message;
            Find<TextBlock>("LastCheck").Text = last == DateTime.MinValue ? "No checks yet." :
                "Last check: " + last.ToLocalTime().ToString("g");
            var progress = Find<ProgressBar>("UpdateProgress");
            progress.IsIndeterminate = busy;
            progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            dashboard.UpdateAvailable = newer;
            dashboard.Find<Border>("UpdateDot").Visibility = newer && !dashboard.InSettings ? Visibility.Visible : Visibility.Collapsed;
            dashboard.Find<Button>("OpenUpdates").Content = newer ? "Updates  ·  " + available : "Updates";
        }
    }
}
