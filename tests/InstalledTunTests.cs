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
        static string TestPublicKey(string privateKey)
        {
            var profile = Profile.Parse("[Interface]\nAddress = 10.91.0.2/32\nPrivateKey = " + privateKey +
                "\n[Peer]\nPublicKey = " + Key() + "\nEndpoint = 127.0.0.1:51831\nAllowedIPs = 0.0.0.0/0\n");
            string key;
            using (var probe = new WireGuardAdapter("WGSplitTestKey"))
            {
                probe.Configure(profile, IPAddress.Loopback);
                probe.Enable();
                probe.Inspect(out key);
            }
            return key;
        }

        static void InstalledTunTests(IPAddress gateway)
        {
            string server = Key(), client = Key(), secret = Key();
            var peer = new {
                endpoints = new[] { new {
                    type = "wireguard", tag = "test", system = false, address = new[] { "10.91.0.1/32" },
                    private_key = server, listen_port = 51831,
                    peers = new[] { new { public_key = TestPublicKey(client), pre_shared_key = secret,
                        allowed_ips = new[] { "10.91.0.2/32" } } }
                } },
                outbounds = new[] { new { type = "direct", tag = "local" } },
                route = new { rules = new object[] {
                    new { ip_cidr = new[] { "198.18.1.1/32" }, action = "route", outbound = "local",
                        override_address = "127.0.0.1", override_port = 29302 },
                    new { action = "reject" }
                } }
            };
            var request = new Request { Command = "connect", Id = Guid.NewGuid().ToString("N"),
                Config = "[Interface]\nAddress = 10.91.0.2/24\nDNS = 8.8.8.8, 1.1.1.1\nPrivateKey = " + client +
                    "\n[Peer]\nPublicKey = " + TestPublicKey(server) + "\nPresharedKey = " + secret +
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
                    remote.StandardInput.Write(new JavaScriptSerializer().Serialize(peer));
                    remote.StandardInput.Close();
                    Assert(!remote.WaitForExit(500), "Local WireGuard peer failed to start.");
                    var state = Protocol.Send(request);
                    Assert(state.Routed && state.State == "on", "Installed TUN failed. " + state.Error);
                    Assert(!DirectRoutes.UsesTunnel(gateway, TunEngine.Name) &&
                        DirectRoutes.UsesTunnel(IPAddress.Parse("198.18.1.1"), TunEngine.Name), "TUN or LAN route missing.");
                    Assert(!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                        "WGSplit", "direct-routes.bin")), "Country routes staged in Windows.");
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
                    Console.WriteLine("Installed TUN passed bidirectional WireGuard TCP with RU rules.");
                    request.Command = "switch";
                    request.ExpectedId = request.Id;
                    request.Direct = "countries/1|direct|RU=vpn";
                    state = Protocol.Send(request);
                    Assert(state.Routed && state.State == "on", "TUN restart with direct default failed. " + state.Error);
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
