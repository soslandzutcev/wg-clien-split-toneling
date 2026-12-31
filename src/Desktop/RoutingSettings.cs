using System;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Windows;
using Microsoft.Win32;

namespace WGSplit
{
    internal sealed partial class App
    {
        static void StartBrokerIfNeeded()
        {
            try
            {
                using (var broker = new ServiceController(Protocol.Service))
                {
                    if (broker.Status != ServiceControllerStatus.Stopped) return;
                    var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"),
                        "start " + Protocol.Service) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
                    using (var child = Process.Start(info)) child.WaitForExit(5000);
                }
            }
            catch { /* The status query will display recovery instructions. */ }
        }

        void SetRouting(bool enable)
        {
            var profile = Selected;
            if (profile == null || state.Active || pending != null) return;
            string original = profile.Direct;
            try
            {
                string direct = null;
                if (enable)
                {
                    var dialog = new OpenFileDialog { Filter = "IPv4 CIDR country list (*.csv)|*.csv", Title = "Load country data" };
                    if (dialog.ShowDialog(Screen) != true) return;
                    direct = RoutingPolicy.LoadCountry(dialog.FileName);
                    var plan = new RoutingPolicy(profile, direct);
                    if (MessageBox.Show(Screen, "Send " + plan.Direct.Length + " networks and .ru domains outside the VPN? " +
                        "The policy will also block external IPv6. Only use country files you trust.", "Apply routing policy",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                }
                else if (MessageBox.Show(Screen, "Remove direct routing and IPv6 protection for this profile?",
                    "Use profile routes", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                profile.Direct = direct;
                vault.Update(profile);
                Update();
            }
            catch (InvalidDataException ex) { profile.Direct = original; Alert(ex.Message); }
            catch { profile.Direct = original; Alert("Could not save this routing policy."); }
        }
    }
}
