using System;
using System.Diagnostics;
using System.IO;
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

        static void InstalledTunTests(IPAddress gateway)
        {
            var server = GeneratePeerKeys();
            var client = GeneratePeerKeys();
            string secret = Key();
            var peer = new {
                endpoints = new[] { new {
                    type = "wireguard", tag = "test", system = false, address = new[] { "10.91.0.1/32" },
                    private_key = server[0], listen_port = 51831, inet4_bind_address = "127.0.0.1",
                    peers = new[] { new { address = "127.0.0.1", port = 51832, public_key = client[1], pre_shared_key = secret,
                        allowed_ips = new[] { "10.91.0.2/32" } } }
                } },
                outbounds = new[] { new { type = "direct", tag = "local" } },
                route = new { auto_detect_interface = true, final = "local", rules = new object[] {
                    new { ip_cidr = new[] { "198.18.1.1/32" }, action = "route", outbound = "local",
                        override_address = "127.0.0.1", override_port = 29302 }
                } }
            };
            var request = new Request { Command = "connect", Id = Guid.NewGuid().ToString("N"),
                Config = "[Interface]\nAddress = 10.91.0.2/24\nListenPort = 51832\nDNS = 8.8.8.8, 1.1.1.1\nPrivateKey = " + client[0] +
                    "\n[Peer]\nPublicKey = " + server[1] + "\nPresharedKey = " + secret +
                    "\nAllowedIPs = 0.0.0.0/0\nEndpoint = 127.0.0.1:51831\n",
                Direct = "countries/1|vpn|RU=direct" };
            var start = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sing-box.exe"),
                "run -c stdin") { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true };
            using (var remote = Process.Start(start))
            {
                var sink = new TcpListener(IPAddress.Loopback, 29302);
                try
                {
                    sink.Start();
                    TunEngine.WriteConfig(remote, new JavaScriptSerializer().Serialize(peer));
                    Assert(!remote.WaitForExit(500), "Local WireGuard peer failed to start.");
                    Console.WriteLine("Exercising country routing through the installed service.");
                    var state = Protocol.Send(request);
                    if (!state.Active)
                    {
                        // This config contains only disposable test keys and is never written to disk.
                        var profile = Profile.Parse(request.Config);
                        var config = TunConfig.Create(profile, new RoutingPolicy(profile, request.Direct),
                            LocalNetworks.Capture(), IPAddress.Loopback);
                        using (var probe = new TunEngine())
                        {
                            try { probe.Start(config.Replace("\"disabled\":true", "\"level\":\"info\""),
                                delegate(object sender, DataReceivedEventArgs entry) { if (entry.Data != null) Console.WriteLine(entry.Data); }); }
                            catch (IOException e) { Console.WriteLine(e.Message); }
                        }
                    }
                    Assert(state.Routed && state.State == "on", "Installed TUN failed. " + state.Error);
                    Assert(!DirectRoutes.UsesTunnel(gateway, TunEngine.Name) &&
                        DirectRoutes.UsesTunnel(IPAddress.Parse("198.18.1.1"), TunEngine.Name), "TUN or LAN route missing.");
                    Assert(!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                        "WGSplit", "direct-routes.bin")), "Country routes staged in Windows.");
                    CheckTunnelPayload(sink);
                    Console.WriteLine("Installed TUN passed bidirectional WireGuard TCP with RU rules.");
                    request.Command = "switch";
                    request.ExpectedId = request.Id;
                    request.Direct = "countries/1|direct|RU=vpn";
                    state = Protocol.Send(request);
                    Assert(state.Routed && state.State == "on", "TUN restart with direct default failed. " + state.Error);
                    request.Direct = null;
                    Console.WriteLine("Exercising the full IPv4 VPN profile.");
                    state = Protocol.Send(request);
                    Assert(state.Routed && state.State == "on", "Full VPN TUN failed. " + state.Error);
                    CheckTunnelPayload(sink);
                    request.Config = request.Config.Replace("0.0.0.0/0", "198.18.1.1/32");
                    Console.WriteLine("Exercising the subnet-only VPN profile.");
                    state = Protocol.Send(request);
                    Assert(state.Routed && state.State == "on", "Subnet-only TUN failed. " + state.Error);
                    Assert(!DirectRoutes.UsesTunnel(IPAddress.Parse("203.0.113.1")), "Subnet-only VPN captured unrelated IPv4.");
                    CheckTunnelPayload(sink);
                    Console.WriteLine("Installed TUN passed bidirectional WireGuard TCP for full VPN and subnet-only profiles.");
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
