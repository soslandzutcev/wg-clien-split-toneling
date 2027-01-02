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
        readonly Forms.ContextMenuStrip menu = CreateMenu();

        internal static Forms.ContextMenuStrip CreateMenu()
        {
            var result = new Forms.ContextMenuStrip();
            var system = System.Drawing.SystemFonts.MenuFont;
            var font = new System.Drawing.Font(system.FontFamily, Math.Max(11.5f, system.SizeInPoints + 2));
            result.Font = font;
            result.Disposed += delegate { font.Dispose(); };
            return result;
        }

        internal static void FillMenu(Forms.ContextMenuStrip menu, IEnumerable<Profile> profiles,
            Status state, string headline, Profile selected, bool busy, Action<Profile> choose,
            Action manage, Action import, Action manual, Action settings, Action quit)
        {
            while (menu.Items.Count > 0) menu.Items[0].Dispose();
            menu.Items.Add("Status: " + headline).Enabled = false;
            if (state.Routed && selected != null && selected.Direct != null)
                menu.Items.Add(CountryRules.Read(selected.Direct).Summary()).Enabled = false;
            if (state.Active && selected != null)
                menu.Items.Add("Addresses: " + selected.Addresses).Enabled = false;
            menu.Items.Add(new Forms.ToolStripSeparator());
            bool canSwitch = !busy && (state.State == "off" || state.Active);
            bool hasProfiles = false, hasActive = false;
            foreach (var profile in profiles)
            {
                hasProfiles = true;
                var item = new Forms.ToolStripMenuItem(profile.Name.Replace("&", "&&")) {
                    Checked = state.Active && profile.Id.ToString("N") == state.Id,
                    Enabled = canSwitch,
                    ToolTipText = profile.Endpoint
                };
                hasActive |= item.Checked;
                item.Click += delegate { choose(profile); };
                menu.Items.Add(item);
            }
            if (state.Active && !hasActive)
            {
                // A deleted or unreadable local profile must still be disconnectable.
                var orphan = new Forms.ToolStripMenuItem("Active tunnel") { Checked = true, Enabled = !busy };
                orphan.Click += delegate { choose(null); };
                menu.Items.Add(orphan);
            }
            if (hasProfiles || state.Active) menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Manage tunnels…", null, delegate { manage(); });
            menu.Items.Add("Import tunnel from file…", null, delegate { import(); }).Enabled = !busy;
            menu.Items.Add("Add manually…", null, delegate { manual(); }).Enabled = !busy;
            menu.Items.Add("Settings", null, delegate { settings(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit app", null, delegate { quit(); });
            int gap = Math.Max(5, menu.Font.Height / 4);
            foreach (Forms.ToolStripItem entry in menu.Items)
                if (entry is Forms.ToolStripMenuItem) entry.Padding = new Forms.Padding(gap, gap, gap * 2, gap);
        }

        internal static string ProfileCommand(Status current, Profile target)
        {
            string command = null;
            if (current.Active)
                command = target == null || current.Id == target.Id.ToString("N") ? "disconnect" : "switch";
            else if (current.State == "off" && target != null) command = "connect";
            return command;
        }

        void Choose(Profile target)
        {
            if (pending != null) return;
            string command = ProfileCommand(state, target);
            if (command == null) return;
            if (command == "connect") view.List.SelectedItem = target;
            Refresh(command, target);
        }

        System.Drawing.Icon idleIcon, connectedIcon;

        internal static System.Drawing.Icon LoadIcon(string name)
        {
            using (var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize))
            {
                var copy = (System.Drawing.Icon)icon.Clone();
                return copy;
            }
        }

        void SetTrayIcon(bool connected)
        {
            var next = connected ? connectedIcon : idleIcon;
            if (tray.Icon != next) tray.Icon = next;
        }

        void SetupTray()
        {
            menu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                FillMenu(menu, profiles, state, view.Find<TextBlock>("Headline").Text, Selected, pending != null,
                    Choose, delegate { Show(); view.Navigate(false); view.Expand(true); },
                    delegate { Show(); view.Navigate(false); Import(); },
                    OpenManual, delegate { Show(); view.Navigate(true); }, Quit);
                e.Cancel = false;
            };
            idleIcon = LoadIcon("WGSplit.ico");
            connectedIcon = LoadIcon("Connected.ico");
            SetTrayIcon(false);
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
            if (state.Retained && MessageBox.Show("Direct routes will stay active and may bypass another VPN. Turn off route retention in Settings to clear them. Quit WG Split?",
                "WG Split", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            quitting = true;
            timer.Stop();
            tray.Dispose();
            menu.Dispose();
            idleIcon.Dispose();
            connectedIcon.Dispose();
            Application.Current.Shutdown();
        }
    }
}
