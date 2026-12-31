using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace WGSplit
{
    internal sealed partial class App
    {
        readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();

        internal static void FillMenu(Forms.ContextMenuStrip menu, IEnumerable<Profile> profiles,
            Status state, string headline, Profile selected, bool busy, Action<Profile> choose,
            Action toggle, Action manage, Action import, Action settings, Action quit)
        {
            while (menu.Items.Count > 0) menu.Items[0].Dispose();
            menu.Items.Add("Status: " + headline).Enabled = false;
            if (state.Routed) menu.Items.Add(RoutingPolicy.Label).Enabled = false;
            if (state.Active && selected != null)
                menu.Items.Add("Addresses: " + selected.Addresses).Enabled = false;
            menu.Items.Add(new Forms.ToolStripSeparator());
            bool canSwitch = !busy && (state.State == "off" || state.Active);
            foreach (var profile in profiles)
            {
                var item = new Forms.ToolStripMenuItem(profile.Name.Replace("&", "&&")) {
                    Checked = state.Active && profile.Id.ToString("N") == state.Id,
                    Enabled = canSwitch,
                    ToolTipText = profile.Endpoint
                };
                item.Click += delegate { choose(profile); };
                menu.Items.Add(item);
            }
            if (state.Active || selected != null || state.State == "missing")
            {
                string text = state.State == "missing" ? "Get WireGuard" : state.Active ? "Disconnect" : "Connect";
                menu.Items.Add(text, null, delegate { toggle(); }).Enabled = canSwitch || state.State == "missing";
                menu.Items.Add(new Forms.ToolStripSeparator());
            }
            menu.Items.Add("Manage tunnels…", null, delegate { manage(); });
            menu.Items.Add("Import tunnel from file…", null, delegate { import(); }).Enabled = !busy && !state.Active;
            menu.Items.Add("Settings", null, delegate { settings(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit app", null, delegate { quit(); });
        }

        void Choose(Profile target)
        {
            if (pending != null) return;
            if (state.Active)
            {
                if (state.Id == target.Id.ToString("N")) Refresh("disconnect");
                else if (MessageBox.Show("Disconnect the current tunnel and connect to " + target.Name +
                    "? Traffic may use the regular network during the switch.", "Switch VPN profile",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
                    Refresh("switch", target);
            }
            else if (state.State == "off")
            {
                view.List.SelectedItem = target;
                Refresh("connect", target);
            }
        }

        void SetupTray()
        {
            menu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                FillMenu(menu, profiles, state, view.Find<TextBlock>("Headline").Text, Selected, pending != null,
                    Choose, Toggle, delegate { Show(); view.Navigate(false); },
                    delegate { Show(); view.Navigate(false); Import(); },
                    delegate { Show(); view.Navigate(true); }, Quit);
                e.Cancel = false;
            };
            tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) Show(); };
            tray.Visible = true;
            Screen.StateChanged += delegate { if (Screen.WindowState == WindowState.Minimized && Enabled("Minimize")) Screen.Hide(); };
            Screen.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (quitting) return;
                e.Cancel = true;
                if (Enabled("CloseTray")) Screen.Hide();
                else Screen.Dispatcher.BeginInvoke(new Action(Quit));
            };
            Application.Current.SessionEnding += delegate { quitting = true; tray.Dispose(); };
        }

        void Show()
        {
            Screen.Show();
            Screen.WindowState = WindowState.Normal;
            Screen.Activate();
        }

        void Quit()
        {
            if (pending != null) { Alert("Please wait for the current operation to finish."); return; }
            if (state.Active && MessageBox.Show("The VPN will keep running. Quit WG Split?", "WG Split",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            quitting = true;
            timer.Stop();
            tray.Dispose();
            Application.Current.Shutdown();
        }
    }
}
