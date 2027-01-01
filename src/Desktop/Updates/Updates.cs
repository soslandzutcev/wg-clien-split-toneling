using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WGSplit
{
    internal sealed partial class App
    {
        static readonly Version Installed = typeof(App).Assembly.GetName().Version;
        readonly DispatcherTimer updateTimer = new DispatcherTimer();
        UpdateDisplay updateWindow;
        DateTime lastCheck;
        Version available;
        ReleaseClient release;
        string installer;
        bool updating;

        internal static TimeSpan UntilNextCheck(DateTime last, DateTime now)
        {
            TimeSpan age = now - last;
            TimeSpan interval = TimeSpan.FromDays(3);
            TimeSpan delay = age < TimeSpan.Zero || age >= interval ? TimeSpan.Zero : interval - age;
            return delay;
        }

        void SetupUpdates()
        {
            using (var prefs = Registry.CurrentUser.CreateSubKey(Settings))
            {
                var ticks = prefs.GetValue("UpdateCheckedUtc");
                if (ticks is long && (long)ticks > 0 && (long)ticks <= DateTime.MaxValue.Ticks)
                    lastCheck = new DateTime((long)ticks, DateTimeKind.Utc);
                Version cached;
                if (Version.TryParse(prefs.GetValue("LatestRelease") as string, out cached) && cached > Installed)
                    available = cached;
            }
            updateWindow = new UpdateDisplay(view);
            updateWindow.Find<Button>("ReleasePage").Click += delegate { Website(); };
            updateWindow.Find<Button>("CheckUpdates").Click += delegate { CheckUpdates(false); };
            updateWindow.Find<Button>("GetUpdate").Click += delegate { GetUpdate(); };
            updateTimer.Tick += delegate { CheckUpdates(true); };
            DisplayUpdate(null);
            ScheduleUpdates();
        }

        void ScheduleUpdates()
        {
            updateTimer.Stop();
            if (quitting || updating) return;
            var delay = UntilNextCheck(lastCheck, DateTime.UtcNow);
            // Re-evaluate the UTC deadline after sleep without an extra network request.
            if (delay > TimeSpan.FromHours(1)) delay = TimeSpan.FromHours(1);
            updateTimer.Interval = delay == TimeSpan.Zero ? TimeSpan.FromSeconds(5) : delay;
            updateTimer.Start();
        }

        void DisplayUpdate(string message)
        {
            updateWindow.Paint(Installed, available, installer != null, updating, lastCheck, message);
        }

        void RecordCheck(ReleaseClient result)
        {
            lastCheck = DateTime.UtcNow;
            if (result != null)
            {
                if (release == null || !release.SamePackage(result)) installer = null;
                release = result;
                available = result.Version > Installed ? result.Version : null;
            }
            using (var prefs = Registry.CurrentUser.CreateSubKey(Settings))
            {
                prefs.SetValue("UpdateCheckedUtc", lastCheck.Ticks, RegistryValueKind.QWord);
                if (result != null) prefs.SetValue("LatestRelease", result.Version.ToString());
            }
        }

        async void CheckUpdates(bool automatic)
        {
            if (updating || quitting) return;
            if (automatic && UntilNextCheck(lastCheck, DateTime.UtcNow) > TimeSpan.Zero)
            {
                ScheduleUpdates();
                return;
            }
            updateTimer.Stop();
            updating = true;
            DisplayUpdate("Checking GitHub Releases…");
            string message = null;
            try
            {
                ReleaseClient result = null;
                try { result = await Task.Run(() => ReleaseClient.Latest()); }
                finally { RecordCheck(result); }
                if (available == null) message = "You're up to date.";
            }
            catch { message = "Could not check for updates. Try again later."; }
            finally
            {
                updating = false;
                DisplayUpdate(message);
                ScheduleUpdates();
            }
        }

        internal static string InstallPrompt(Version version, bool active)
        {
            string action = active ? "Disconnect the VPN, close WG Split and open Windows Installer" :
                "Close WG Split and open Windows Installer";
            string warning = active ? "Traffic may use your regular connection until you reconnect.\n\n" : "";
            string prompt = action + " for " + version + "?\n\n" + warning +
                "Your profiles will be kept. Windows may show an unknown publisher for unsigned releases.";
            return prompt;
        }

        internal static Status PrepareInstall(Status confirmed, Func<Request, Status> send)
        {
            var current = send(new Request { Command = "status" });
            if (confirmed.Active && current.Active && !string.IsNullOrEmpty(confirmed.Id) && current.Id == confirmed.Id)
                current = send(new Request { Command = "disconnect", ExpectedId = confirmed.Id });
            return current;
        }

        async void GetUpdate()
        {
            if (updating || quitting || available == null) return;
            updateTimer.Stop();
            updating = true;
            string message = null;
            try
            {
                if (installer == null)
                {
                    // Never trust cached registry data for a download. Resolve the asset through GitHub.
                    if (release == null)
                    {
                        DisplayUpdate("Checking the latest installer…");
                        RecordCheck(await Task.Run(() => ReleaseClient.Latest()));
                    }
                    DisplayUpdate("Downloading and verifying the installer…");
                    if (available == null) { message = "You're up to date."; return; }
                    var folder = Path.Combine(Path.GetTempPath(), "WGSplit-" + Guid.NewGuid().ToString("N"));
                    installer = await release.DownloadAsync(folder);
                    message = state.Active ? "SHA-256 verified. You’ll be asked to disconnect the VPN before installation." :
                        "SHA-256 verified. Ready to install.";
                    return;
                }
                if (pending != null)
                {
                    message = "Wait for the current operation to finish, then try again.";
                    return;
                }
                var confirmed = state;
                if (MessageBox.Show(updateWindow.Window, InstallPrompt(available, confirmed.Active),
                    "Install update", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
                if (quitting) return;
                if (pending != null) { message = "VPN operation in progress. Try again shortly."; return; }
                DisplayUpdate("Checking the VPN and installer…");
                pending = "Preparing update";
                Update();
                if (polling != null) await polling;
                using (var file = File.OpenRead(installer))
                {
                    release.Verify(file);
                    state = await Task.Run(() => PrepareInstall(confirmed, Protocol.Send));
                    if (state.State != "off" && state.State != "missing")
                    {
                        message = state.Active ? "The VPN is still active. Check the selected profile and try again." :
                            "Could not verify VPN status. Check the WG Split service and try again.";
                        return;
                    }
                    Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true });
                }
                updateWindow.Window.Hide();
                pending = null;
                Quit();
            }
            catch (InvalidDataException)
            {
                installer = null;
                message = "Installer verification failed. Nothing was launched. Check again.";
            }
            catch
            {
                if (installer != null && !File.Exists(installer)) installer = null;
                message = "Update interrupted. Try again or open Project releases.";
            }
            finally
            {
                if (!quitting && pending == "Preparing update")
                {
                    pending = null;
                    polling = null;
                    Update();
                    Refresh("status");
                }
                updating = false;
                DisplayUpdate(message);
                ScheduleUpdates();
            }
        }
    }
}
