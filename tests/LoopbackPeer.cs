using System;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Threading;

namespace WGSplit
{
    internal static partial class Tests
    {
        const string PeerName = "WGSplitTestPeer";
        static readonly string Tools = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard");

        static string TestTool(string executable, string arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(Tools, executable), arguments) {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true
            };
            using (var tool = Process.Start(start))
            {
                if (!tool.WaitForExit(15000))
                {
                    tool.Kill();
                    throw new System.TimeoutException("Test peer tool timed out.");
                }
                Assert(tool.ExitCode == 0, "Test peer tool failed: " + executable);
                string output = tool.StandardOutput.ReadToEnd().Trim();
                return output;
            }
        }

        static void CheckHandshake(string placeholder)
        {
            string clientPublic = TestTool("wg.exe", "show " + Tunnel.Name + " public-key");
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, PeerName + ".conf");
            // Ephemeral credentials on a disposable runner. Both UDP sockets are on the same host.
            string peer = "[Interface]\nAddress = 198.51.100.1/32\nListenPort = 51828\nPrivateKey = " + Key() +
                "\n[Peer]\nPublicKey = " + clientPublic + "\nAllowedIPs = 192.0.2.2/32\n";
            bool added = false;
            File.WriteAllText(path, peer, Profile.Utf8);
            try
            {
                TestTool("wireguard.exe", "/installtunnelservice \"" + path + "\"");
                added = true;
                using (var service = new ServiceController("WireGuardTunnel$" + PeerName))
                    service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
                string peerPublic = TestTool("wg.exe", "show " + PeerName + " public-key");
                TestTool("wg.exe", "set " + Tunnel.Name + " peer " + placeholder + " remove peer " +
                    peerPublic + " endpoint 127.0.0.1:51828 allowed-ips 192.0.2.1/32 persistent-keepalive 2");
                DateTime until = DateTime.UtcNow.AddSeconds(25);
                Status status;
                do
                {
                    Thread.Sleep(1000);
                    status = Protocol.Send(new Request { Command = "status" });
                } while (status.Handshake == 0 && DateTime.UtcNow < until);
                Assert(status.State == "on" && status.Handshake > 0, "WireGuardNT loopback handshake failed.");
                Console.WriteLine("Local WireGuard peer handshake confirmed by the installed broker.");
            }
            finally
            {
                try
                {
                    if (added)
                    {
                        using (var service = new ServiceController("WireGuardTunnel$" + PeerName))
                        {
                            if (service.Status == ServiceControllerStatus.Running) service.Stop();
                            service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                        }
                        TestTool("wireguard.exe", "/uninstalltunnelservice " + PeerName);
                    }
                }
                finally { File.Delete(path); }
            }
        }
    }
}
