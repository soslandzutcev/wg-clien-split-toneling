using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;

namespace WGSplit
{
    internal static class Tunnel
    {
        public const string Name = "WGSplit-781EC610";
        const string Service = "WireGuardTunnel$" + Name;
        static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard");
        static readonly string WireGuard = Path.Combine(Folder, "wireguard.exe");
        static readonly string Wg = Path.Combine(Folder, "wg.exe");
        static readonly string Session = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Name + ".conf.dpapi");
        static readonly string Marker = Session + ".id";

        [StructLayout(LayoutKind.Sequential)]
        struct Blob { public int Length; public IntPtr Data; }
        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CryptProtectData(ref Blob input, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, uint flags, out Blob output);
        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr pointer);

        // WireGuard requires the tunnel name as the DPAPI description. Runs under LocalSystem.
        public static byte[] Protect(byte[] bytes)
        {
            GCHandle pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var input = new Blob { Length = bytes.Length, Data = pin.AddrOfPinnedObject() };
                Blob output;
                if (!CryptProtectData(ref input, Name, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                try
                {
                    var cipher = new byte[output.Length];
                    Marshal.Copy(output.Data, cipher, 0, output.Length);
                    return cipher;
                }
                finally { LocalFree(output.Data); }
            }
            finally { pin.Free(); Array.Clear(bytes, 0, bytes.Length); }
        }

        static void SaveSession(Profile profile, string id)
        {
            var acl = new FileSecurity();
            acl.SetAccessRuleProtection(true, false);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            acl.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, AccessControlType.Allow));
            byte[] data = Protect(Profile.Utf8.GetBytes(profile.Config));
            using (var file = new FileStream(Session, FileMode.CreateNew, FileSystemRights.FullControl,
                FileShare.None, 4096, FileOptions.WriteThrough, acl))
                file.Write(data, 0, data.Length);
            File.WriteAllText(Marker, id);
        }

        static string Run(string path, string args, int timeout, bool capture)
        {
            var start = new ProcessStartInfo(path, args) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = capture,
                WorkingDirectory = Path.GetDirectoryName(path)
            };
            using (var process = Process.Start(start))
            {
                if (!process.WaitForExit(timeout))
                {
                    process.Kill();
                    throw new System.TimeoutException();
                }
                if (process.ExitCode != 0) throw new IOException();
                string output = capture ? process.StandardOutput.ReadToEnd() : "";
                return output;
            }
        }

        static bool Exists()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Service))
            {
                if (key == null) return false;
                string path = (string)key.GetValue("ImagePath", "");
                string expected = "\"" + WireGuard + "\" /tunnelservice \"" + Session + "\"";
                if (!File.Exists(Session) || !string.Equals(path, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Tunnel name already in use.");
                return true;
            }
        }

        static bool ForeignTunnel()
        {
            var services = ServiceController.GetServices();
            try
            {
                bool active = services.Any(s => s.ServiceName.StartsWith("WireGuardTunnel$", StringComparison.OrdinalIgnoreCase)
                    && !s.ServiceName.Equals(Service, StringComparison.OrdinalIgnoreCase) && s.Status != ServiceControllerStatus.Stopped);
                return active;
            }
            finally { foreach (var item in services) item.Dispose(); }
        }

        static long LatestHandshake()
        {
            try
            {
                var output = Run(Wg, "show " + Name + " latest-handshakes", 3000, true);
                long time;
                if (long.TryParse(output.Trim().Split('\t').Last(), out time)) return time;
            }
            catch { /* Missing statistics must not turn a running adapter into a connected peer. */ }
            return 0;
        }

        public static Status Inspect()
        {
            var result = new Status();
            if (!Exists())
            {
                if (!File.Exists(WireGuard)) result.State = "missing";
                return result;
            }
            result.Id = File.Exists(Marker) ? File.ReadAllText(Marker) : "";
            using (var controller = new ServiceController(Service))
            {
                var state = controller.Status;
                if (state == ServiceControllerStatus.Running)
                {
                    result.State = "on";
                    result.Handshake = LatestHandshake();
                }
                else result.State = state == ServiceControllerStatus.Stopped ? "failed" : "pending";
            }
            return result;
        }

        public static void Stop()
        {
            if (Exists())
            {
                using (var controller = new ServiceController(Service))
                {
                    if (controller.Status != ServiceControllerStatus.Stopped)
                    {
                        if (controller.Status != ServiceControllerStatus.StopPending) controller.Stop();
                        controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(12));
                    }
                }
                Run(Path.Combine(Environment.SystemDirectory, "sc.exe"), "delete " + Service, 5000, false);
                for (int i = 0; i < 50 && Exists(); i++) Thread.Sleep(100);
                if (Exists()) throw new IOException();
            }
            File.Delete(Session);
            File.Delete(Marker);
        }

        public static Status Handle(Request request)
        {
            if (request == null || request.Version != 1) throw new InvalidDataException();
            if (request.Command == "disconnect" || request.Command == "switch")
            {
                var current = Inspect();
                if (current.Active && current.Id != request.ExpectedId)
                {
                    current.Error = "The active profile changed. Please try again.";
                    return current;
                }
            }
            if (request.Command == "disconnect") Stop();
            else if (request.Command == "connect" || request.Command == "switch")
            {
                Guid id;
                if (!Guid.TryParseExact(request.Id, "N", out id) || request.Config == null) throw new InvalidDataException();
                Profile p = Profile.Parse(request.Config);
                var state = Inspect();
                if ((state.Active && request.Command != "switch") || !File.Exists(WireGuard)) return state;
                if (ForeignTunnel())
                {
                    state.Error = "Another WireGuard tunnel is active. Disconnect it first. No network settings were changed.";
                    return state;
                }
                Stop();
                state = new Status();
                try
                {
                    SaveSession(p, id.ToString("N"));
                    Run(WireGuard, "/installtunnelservice \"" + Session + "\"", 18000, false);
                    if (!Exists()) throw new IOException();
                    Run(Path.Combine(Environment.SystemDirectory, "sc.exe"), "config " + Service + " start= demand", 5000, false);
                    using (var controller = new ServiceController(Service))
                        controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(12));
                }
                catch
                {
                    Stop();
                    state.Error = "Could not start the tunnel. Check the endpoint, DNS and WireGuard log.";
                    return state;
                }
            }
            else if (request.Command != "status") throw new InvalidDataException();
            var response = Inspect();
            return response;
        }
    }
}
