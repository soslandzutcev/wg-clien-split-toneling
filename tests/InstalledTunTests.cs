using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Web.Script.Serialization;

namespace WGSplit
{
    internal static partial class Tests
    {
        static string[] GeneratePeerKeys()
        {
            var start = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sing-box.exe"),
                "generate wg-keypair") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using (var child = Process.Start(start))
            {
                string output = child.StandardOutput.ReadToEnd();
                Assert(child.WaitForExit(5000) && child.ExitCode == 0, "Generate ephemeral peer keys.");
                var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                Assert(lines.Length == 2 && lines[0].StartsWith("PrivateKey: ") &&
                    lines[1].StartsWith("PublicKey: "), "Read generated peer keys.");
                var keys = new[] { lines[0].Substring(12), lines[1].Substring(11) };
                return keys;
            }
        }

        static void CheckTunnelPayload(TcpListener sink)
        {
            using (var sender = new TcpClient())
            {
                Assert(sender.ConnectAsync(IPAddress.Parse("198.18.1.1"), 9001).Wait(6000), "TUN TCP timed out");
                sender.GetStream().WriteByte(79);
                var accept = sink.AcceptTcpClientAsync();
                Assert(accept.Wait(8000), "No encrypted traffic received at local WireGuard peer");
                using (var received = accept.Result)
                {
                    received.ReceiveTimeout = sender.ReceiveTimeout = 5000;
                    Assert(received.GetStream().ReadByte() == 79, "Forwarded TCP payload");
                    received.GetStream().WriteByte(80);
                    Assert(sender.GetStream().ReadByte() == 80, "Returned TCP payload");
                }
            }
        }

        static void CheckUdp()
        {
            using (var echo = new UdpClient(new IPEndPoint(IPAddress.Loopback, 29302)))
            using (var sender = new UdpClient(AddressFamily.InterNetwork))
            {
                echo.Client.ReceiveTimeout = sender.Client.ReceiveTimeout = 5000;
                var remote = new IPEndPoint(IPAddress.Any, 0);
                var token = Guid.NewGuid().ToByteArray();
                sender.Connect(IPAddress.Parse("198.18.1.1"), 9001);
                sender.Send(token, token.Length);
                var arrived = echo.Receive(ref remote);
                Assert(arrived.SequenceEqual(token), "WireGuard UDP request");
                echo.Send(arrived, arrived.Length, remote);
                Assert(sender.Receive(ref remote).SequenceEqual(token), "WireGuard UDP response");
            }
        }

        static void CheckFullTunnel(Request request, TcpListener sink, TunDnsServer dns)
        {
            string label = request.Direct == null ? "full IPv4" : "RU Direct";
            int before = dns.Answers;
            var state = Protocol.Send(request);
            Assert(state.State == "on" && state.Routed, label + " failed to start. " + state.Error);
            Assert(DirectRoutes.UsesTunnel(IPAddress.Parse("198.19.1.53")), "Expected TUN to cover benchmark DNS");
            CheckTunnelPayload(sink);
            CheckUdp();
            Console.WriteLine("Installed {0} passed bidirectional TCP and UDP.", label);
            string name = Guid.NewGuid().ToString("N") + ".test.";
            var lookup = Dns.GetHostAddressesAsync(name);
            Assert(lookup.Wait(8000) && lookup.Result.Contains(IPAddress.Parse("198.18.1.1")) &&
                dns.Answers > before, "Windows resolver did not receive the unique test answer via WireGuard.");
            Console.WriteLine("Installed {0} passed Windows DNS through the disposable peer.", label);
            var report = WaitForCheck();
            Assert(report.DnsCheck == "verified" && report.Handshake == 0, "Startup check failed: " + report.Diagnostics);
            Console.WriteLine("Installed {0} verified the startup DNS check.", label);
            for (int i = 0; i < 20 && (report.Received <= state.Received || report.Sent <= state.Sent); i++)
            {
                Thread.Sleep(100);
                report = Protocol.Send(new Request { Command = "status" });
            }
            Assert(!report.CountersUnavailable && report.Received > state.Received && report.Sent > state.Sent &&
                report.Usage != null && report.Usage.ProfileId == request.Id &&
                report.Usage.TotalRx >= report.Received && report.Usage.TotalTx >= report.Sent,
                label + " did not count traffic through Wintun.");
            Console.WriteLine("Installed {0} counted TUN RX={1} TX={2} bytes.", label, report.Received, report.Sent);
        }

        static Status WaitForCheck()
        {
            Status status = null;
            for (int i = 0; i < 48; i++)
            {
                status = Protocol.Send(new Request { Command = "status" });
                if (status.DnsCheck != "checking") break;
                Thread.Sleep(200);
            }
            return status;
        }

        static void InstalledTunTests(IPAddress gateway)
        {
            var home = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Select(n => n.GetIPProperties()).First(n => n.GatewayAddresses.Any(g => g.Address.Equals(gateway)));
            var ipv4 = home.UnicastAddresses.First(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Address;
            CheckPeer(gateway, IPAddress.Loopback);
            CheckPeer(gateway, ipv4);
        }

        static void CheckPeer(IPAddress gateway, IPAddress transport)
        {
            bool loopback = IPAddress.IsLoopback(transport);
            Console.WriteLine("Installed peer binding: " + (loopback ? "loopback" : "local Ethernet address"));
            var server = GeneratePeerKeys();
            var client = GeneratePeerKeys();
            string secret = Key();
            var peer = new {
                endpoints = new[] { new {
                    type = "wireguard", tag = "test", system = false, address = new[] { "10.91.0.1/32" },
                    private_key = server[0], listen_port = 51831, inet4_bind_address = transport.ToString(),
                    peers = new[] { new { address = transport.ToString(), port = 51832, public_key = client[1], pre_shared_key = secret,
                        allowed_ips = new[] { "10.91.0.2/32" } } }
                } },
                outbounds = new[] { new { type = "direct", tag = "local" } },
                route = new { auto_detect_interface = true, final = "local", rules = new object[] {
                    new { ip_cidr = new[] { "198.19.1.53/32" }, port = 53, action = "route", outbound = "local",
                        override_address = "127.0.0.1", override_port = 29303 },
                    new { ip_cidr = new[] { "198.18.1.1/32" }, action = "route", outbound = "local",
                        override_address = "127.0.0.1", override_port = 29302 },
                    new { action = "reject" }
                } }
            };
            var request = new Request { Command = "connect", Id = Guid.NewGuid().ToString("N"),
                Config = "[Interface]\nAddress = 10.91.0.2/24\nListenPort = 51832\nPrivateKey = " + client[0] +
                    "\n[Peer]\nPublicKey = " + server[1] + "\nPresharedKey = " + secret +
                    "\nAllowedIPs = 198.18.1.1/32\nEndpoint = " + transport + ":51831\n" };
            if (!loopback) request.Config = request.Config.Replace("ListenPort = 51832\n", "");
            var start = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sing-box.exe"),
                "run -c stdin") { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true };
            using (var dns = new TunDnsServer())
            using (var remote = Process.Start(start))
            {
                var sink = new TcpListener(IPAddress.Loopback, 29302);
                try
                {
                    sink.Start();
                    TunEngine.WriteConfig(remote, new JavaScriptSerializer().Serialize(peer));
                    Assert(!remote.WaitForExit(500), "Local WireGuard peer failed to start.");
                    var state = Protocol.Send(request);
                    Assert(state.Routed && state.State == "on", "Installed TUN failed. " + state.Error);
                    Assert(!DirectRoutes.UsesTunnel(gateway, TunEngine.Name) &&
                        DirectRoutes.UsesTunnel(IPAddress.Parse("198.18.1.1"), TunEngine.Name), "TUN or LAN route missing.");
                    Assert(!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                        "WGSplit", "direct-routes.bin")), "Country routes staged in Windows.");
                    Assert(!DirectRoutes.UsesTunnel(IPAddress.Parse("203.0.113.1")), "Subnet-only VPN captured unrelated IPv4.");
                    CheckTunnelPayload(sink);
                    Console.WriteLine("Installed TUN passed bidirectional WireGuard TCP for the subnet-only profile.");
                    request.Command = "switch";
                    request.ExpectedId = request.Id;
                    request.Config = request.Config.Replace("[Peer]", "DNS = 198.19.1.53, 198.19.1.54\n[Peer]")
                        .Replace("198.18.1.1/32", "0.0.0.0/0, ::/0");
                    CheckFullTunnel(request, sink, dns);
                    request.Direct = "countries/1|vpn|RU=direct";
                    CheckFullTunnel(request, sink, dns);
                    var usage = Protocol.Send(new Request { Command = "status" }).Usage;
                    var stopped = Protocol.Send(new Request { Command = "disconnect", ExpectedId = request.Id });
                    Assert(!stopped.Active && stopped.Usage.TotalRx >= usage.TotalRx && stopped.Usage.TotalTx >= usage.TotalTx &&
                        stopped.Sent == 0 && stopped.Received == 0, "Session closed with profile totals");
                    Protocol.Send(new Request { Command = "status", Id = Guid.NewGuid().ToString("N") });
                    var saved = Protocol.Send(new Request { Command = "status", Id = request.Id });
                    Assert(saved.Usage.TotalRx == stopped.Usage.TotalRx && saved.Usage.TotalTx == stopped.Usage.TotalTx,
                        "Saved TUN totals survive profile changes");
                    Console.WriteLine("Verified saved TUN totals after disconnect.");
                    request.Command = "connect";
                    if (loopback)
                    {
                        remote.Kill();
                        remote.WaitForExit();
                        var withoutPeer = Protocol.Send(request);
                        Assert(withoutPeer.Active, "Could not start offline test");
                        var failure = WaitForCheck();
                        Assert(failure.Active && !failure.Connected && failure.DnsCheck != "verified" &&
                            failure.DnsCheck != "checking" && failure.DnsCheck != "skipped" && failure.DnsCheck != null,
                            "A dead peer cannot pass the startup check");
                        Console.WriteLine("Installed offline peer reported " + failure.DnsCheck + " while TUN remained up.");
                    }
                }
                finally
                {
                    sink.Stop();
                    if (!remote.HasExited) { remote.Kill(); remote.WaitForExit(); }
                    var disconnected = Protocol.Send(new Request { Command = "disconnect", ExpectedId = request.Id });
                    Assert(disconnected.State == "off", "Could not release TUN.");
                }
            }
        }
    }
}
