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


        void SetRouting(Profile profile, string policy)
        {
            if (profile == null || profile != Selected || state.Active || pending != null) return;
            string original = profile.Direct;
            try
            {
                if (policy != null)
                {
                    new RoutingPolicy(profile, policy);
                    string message = CountryRules.Read(policy).Summary() + "\n\nDirect traffic bypasses WireGuard on this computer. Save the rules for the next connection?";
                    if (MessageBox.Show(Screen, message, "Confirm routing policy", MessageBoxButton.YesNo,
                        MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                }
                else if (MessageBox.Show(Screen, "Remove country routing? Full IPv4 tunnels still block external IPv6.",
                    "Use profile routes", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                profile.Direct = policy;
                vault.Update(profile);
                view.Navigate(false);
                Update();
            }
            catch (InvalidDataException ex) { profile.Direct = original; Alert(ex.Message); }
            catch { profile.Direct = original; Alert("Could not save this routing policy."); }
        }
    }
}
