using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WGSplit
{
    internal sealed partial class App
    {
        const string Settings = @"Software\WGSplit\Desktop", Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WGSplit", "Profiles");
        readonly Vault vault = new Vault(Folder);
        readonly ObservableCollection<Profile> profiles = new ObservableCollection<Profile>();
        readonly Dashboard view = new Dashboard();
        readonly DispatcherTimer timer = new DispatcherTimer();
        Status state = new Status { State = "checking" };
        bool quitting;
        Task<Status> polling;
        string pending;
        Window Screen { get { Window window = view.Window; return window; } }
        Profile Selected { get { var profile = view.List.SelectedItem as Profile; return profile; } }

        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--remove-startup")
            {
                DisableStartup();
                return;
            }
            bool first;
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WGSplit.Desktop.v1", out first))
            {
                if (!first) { activate.Set(); return; }
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                try
                {
                    var app = new App();
                    var registration = ThreadPool.RegisterWaitForSingleObject(activate,
                        delegate { application.Dispatcher.BeginInvoke(new Action(app.Show)); }, null, -1, false);
                    application.Startup += delegate { app.Start(); };
                    application.Run();
                    registration.Unregister(null);
                }
                catch { MessageBox.Show("WG Split could not start. Try repairing the installation.", "WG Split"); }
            }
        }

        void Start()
        {
            LoadSettings();
            StartBrokerIfNeeded();
            SetupTray();
            SetupUpdates();
            view.Editor.Apply += SetRouting;
            view.Power.Click += delegate { Toggle(); };
            BindManualEntry();
            view.Import.Click += delegate { Import(); };
            view.Remove.Click += delegate { Remove(); };
            view.Find<Button>("Website").Click += delegate { Website(); };
            bool unreadable = false;
            if (Directory.Exists(Folder))
                foreach (string file in Directory.EnumerateFiles(Folder, "*.profile"))
                {
                    Guid id;
                    if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out id)) continue;
                    try { profiles.Add(vault.Load(id)); }
                    catch { unreadable = true; }
                }
            view.List.ItemsSource = profiles;
            string selected = (string)Registry.GetValue(@"HKEY_CURRENT_USER\" + Settings, "Selected", "");
            view.List.SelectedItem = profiles.FirstOrDefault(p => p.Id.ToString("N") == selected) ?? profiles.FirstOrDefault();
            view.List.SelectionChanged += delegate {
                if (Selected != null)
                    Registry.SetValue(@"HKEY_CURRENT_USER\" + Settings, "Selected", Selected.Id.ToString("N"));
                Update();
                if (Selected != null && !state.Active) Refresh("status");
            };
            Screen.IsVisibleChanged += delegate {
                if (Screen.IsVisible) Refresh("status");
                else view.UpdateSpeed(null, 0);
            };
            Screen.StateChanged += delegate {
                if (Screen.WindowState == WindowState.Normal) Refresh("status");
                else view.UpdateSpeed(null, 0);
            };
            timer.Tick += delegate { Refresh("status"); };
            Update();
            if (!Enabled("Hidden") || unreadable) Show();
            else Refresh("status");
            if (unreadable) Alert("Some encrypted profiles could not be opened. Import them again from your original files.");
        }

        void Alert(string text)
        {
            Show();
            MessageBox.Show(Screen, text, "WG Split", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        void Website()
        {
            try { Process.Start("https://github.com/soslandzutcev/wg-clien-split-toneling/releases/latest"); }
            catch { Alert("Visit https://github.com/soslandzutcev/wg-clien-split-toneling/releases/latest to repair WG Split."); }
        }

        void Import()
        {
            var dialog = new OpenFileDialog { Filter = "WireGuard configuration (*.conf)|*.conf", CheckFileExists = true, Title = "Import a WireGuard profile" };
            if (dialog.ShowDialog(Screen) != true) return;
            try
            {
                SaveProfile(Profile.Import(dialog.FileName));
            }
            catch (InvalidDataException ex) { Alert(ex.Message); }
            catch { Alert("Could not import this file. Check its encoding and file permissions."); }
        }

        void Remove()
        {
            if (pending != null) return;
            if (!state.Active || profiles.Count == 1)
            {
                ConfirmRemoval(Selected ?? profiles.FirstOrDefault());
                return;
            }
            var options = new ContextMenu { PlacementTarget = view.Remove,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var profile in profiles)
            {
                var option = new MenuItem {
                    Header = new TextBlock { Text = profile.Name + (state.Id == profile.Id.ToString("N") ? "  (active)" : "") },
                    Padding = new Thickness(10, 6, 12, 6)
                };
                option.Click += delegate { ConfirmRemoval(profile); };
                options.Items.Add(option);
            }
            options.IsOpen = true;
        }

        async void ConfirmRemoval(Profile item)
        {
            if (item == null || pending != null || !profiles.Contains(item)) return;
            string id = item.Id.ToString("N");
            bool disconnect = state.Active && state.Id == id;
            string message = (disconnect ? "Disconnect and remove " : "Remove ") + "“" + item.Name +
                "” and its traffic totals?\n\nThe saved configuration will be deleted. Keep a backup if you need it again.";
            if (MessageBox.Show(Screen, message, "Remove VPN profile", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            try
            {
                pending = "Removing profile";
                Update();
                if (polling != null) await polling;
                var forget = new Request { Command = "forget", Id = id, ExpectedId = disconnect ? id : null };
                var answer = await Task.Run(() => Protocol.Send(forget));
                if (!string.IsNullOrEmpty(answer.Error)) { Alert(answer.Error); return; }
                if (answer.State == "unknown" || (answer.Active && answer.Id == id)) throw new IOException();
                state = answer;
                if (!answer.Active) view.UpdateSpeed(null, 0);
                File.Delete(vault.PathFor(item.Id));
                profiles.Remove(item);
                view.List.SelectedItem = state.Active ? profiles.FirstOrDefault(p => p.Id.ToString("N") == state.Id)
                    : profiles.FirstOrDefault();
            }
            catch { Alert("Could not remove the profile and traffic totals. Check the WG Split service."); }
            finally
            {
                polling = null;
                pending = null;
                Update();
                Refresh("status");
            }
        }

        void Toggle()
        {
            if (!view.Power.IsEnabled) return;
            if (state.State == "missing") Website();
            else Refresh(state.Active ? "disconnect" : "connect");
        }

        void Update()
        {
            view.Paint(Selected, state, pending);
            SetTrayIcon(pending == null && state.Connected);
            tray.Text = "WG Split · " + view.Find<TextBlock>("Headline").Text;
        }

        async void Refresh(string command, Profile target = null)
        {
            if (pending != null || quitting || (command == "status" && polling != null)) return;
            timer.Stop();
            var previous = polling;
            var req = new Request { Command = command, ExpectedId = state.Id };
            if (command == "status" && Selected != null) req.Id = Selected.Id.ToString("N");
            if (command == "connect" || command == "switch")
            {
                target = target ?? Selected;
                if (target == null) { timer.Start(); return; }
                req.Id = target.Id.ToString("N");
                req.Config = target.Config;
                req.Direct = target.Direct;
                pending = command == "switch" ? "Switching tunnel" : "Connecting";
            }
            if (command == "disconnect") pending = "Disconnecting";
            if (command != "status") Update();
            Status before = state;
            try
            {
                if (previous != null)
                {
                    try { await previous; }
                    catch { /* Recheck the session in the broker. */ }
                }
                polling = Task.Run(() => Protocol.Send(req));
                state = await polling;
            }
            catch
            {
                state = new Status { State = "unknown", Error = "Install WG Split with the MSI and check that WG Split Service is running. Use the Windows account that installed it." };
            }
            if (quitting || (command == "status" && pending != null)) return;
            if (state.Active) view.List.SelectedItem = profiles.FirstOrDefault(p => p.Id.ToString("N") == state.Id);
            pending = null;
            polling = null;
            bool visible = Screen.IsVisible && Screen.WindowState != WindowState.Minimized;
            view.UpdateSpeed(visible ? state : null, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
            if (command == "status" && state.State == "on" && before.State == "on" && state.Id == before.Id &&
                state.Handshake == before.Handshake && before.Routed == state.Routed &&
                state.Diagnostics == before.Diagnostics && state.DnsCheck == before.DnsCheck &&
                state.CountersUnavailable == before.CountersUnavailable &&
                state.Connected == (connectedIcon == tray.Icon))
                view.PaintTraffic(Selected, state);
            else Update();
            if (command == "status" && !state.Active && Selected != null && Selected.Id.ToString("N") != req.Id)
            {
                Refresh("status");
                return;
            }
            if (command != "status")
            {
                if (!string.IsNullOrEmpty(state.Error)) Alert(state.Error);
                else if (Enabled("Notifications"))
                    tray.ShowBalloonTip(3000, "WG Split", view.Find<TextBlock>("Headline").Text, System.Windows.Forms.ToolTipIcon.Info);
            }
            timer.Interval = TimeSpan.FromSeconds(state.DnsCheck == "checking" ? 1 : visible ? (state.State == "on" ? 1 : 10) : 45);
            timer.Start();
        }
    }
}
