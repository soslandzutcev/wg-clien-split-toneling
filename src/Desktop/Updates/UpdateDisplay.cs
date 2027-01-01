using System;
using System.Windows;
using System.Windows.Controls;

namespace WGSplit
{
    internal sealed partial class Dashboard
    {
        public void PaintUpdate(Version installed, Version available, bool downloaded, bool busy, string details)
        {
            bool newer = available != null && available > installed;
            var action = Find<Button>("GetUpdate");
            action.Visibility = newer ? Visibility.Visible : Visibility.Collapsed;
            action.Content = downloaded ? "Install update" : "Download";
            action.IsEnabled = !busy;
            Find<Button>("CheckUpdates").IsEnabled = !busy;
            Find<TextBlock>("UpdateTitle").Text = newer ? "WG Split " + available + " available" :
                "WG Split " + installed.ToString(3) + " installed";
            Find<TextBlock>("UpdateDetails").Text = details;
            Find<Border>("UpdateDot").Visibility = newer ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
