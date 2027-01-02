using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace WGSplit
{
    internal sealed partial class Dashboard
    {
        static readonly string[] Units = { "B", "KB", "MB", "GB", "TB", "PB", "EB" };

        internal static string FormatBytes(long bytes)
        {
            double value = bytes;
            int unit = 0;
            while (value >= 1000 && unit < Units.Length - 1)
            {
                value /= 1000;
                unit++;
            }
            string text = value.ToString(unit == 0 ? "0" : "0.##", CultureInfo.InvariantCulture) + " " + Units[unit];
            return text;
        }

        readonly SessionSpeed speed = new SessionSpeed();

        public void UpdateSpeed(Status status, double now)
        {
            if (status == null || status.State != "on" || status.CountersUnavailable) speed.Clear();
            else speed.Add(status, now);
            SetVolume("RateRx", speed.Down, "/s");
            SetVolume("RateTx", speed.Up, "/s");
        }

        void SetVolume(string name, long value, string suffix = "")
        {
            var label = Find<TextBlock>(name);
            if (label.Tag is long && (long)label.Tag == value) return;
            label.Tag = value;
            label.Text = value < 0 ? "—" : FormatBytes(value) + suffix;
        }

        public void PaintTraffic(Profile profile, Status status)
        {
            bool online = status.State == "on" && !status.CountersUnavailable;
            Find<StackPanel>("SessionTraffic").Visibility = online ? Visibility.Visible : Visibility.Collapsed;
            if (online)
            {
                SetVolume("SessionRx", status.Received);
                SetVolume("SessionTx", status.Sent);
            }
            Find<Border>("UsageCard").Visibility = profile == null ? Visibility.Collapsed : Visibility.Visible;
            if (profile == null) return;
            var t = status.Usage;
            if (t != null && t.ProfileId != profile.Id.ToString("N")) t = null;
            SetVolume("TodayRx", t == null ? -1 : t.TodayRx);
            SetVolume("TodayTx", t == null ? -1 : t.TodayTx);
            SetVolume("MonthRx", t == null ? -1 : t.MonthRx);
            SetVolume("MonthTx", t == null ? -1 : t.MonthTx);
            SetVolume("TotalRx", t == null ? -1 : t.TotalRx);
            SetVolume("TotalTx", t == null ? -1 : t.TotalTx);
            Find<TextBlock>("UsageWarning").Visibility = t != null && t.SaveFailed ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
