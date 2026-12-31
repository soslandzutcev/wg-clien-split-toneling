using System;
using System.Net;
using System.Threading;

namespace WGSplit
{
    internal static partial class Tests
    {
        static void CheckHandshake(string config, string placeholder, string id)
        {
            // Derive the ephemeral client public key through the driver's API.
            string clientPublic;
            using (var probe = new WireGuardAdapter("WGSplitTestKey"))
            {
                probe.Configure(Profile.Parse(config), IPAddress.Loopback);
                probe.Enable();
                probe.Inspect(out clientPublic);
            }
            using (var peer = new WireGuardAdapter("WGSplitTestPeer"))
            {
                string secret = Key();
                string server = "[Interface]\nAddress = 198.51.100.1/32\nListenPort = 51828\nPrivateKey = " + Key() +
                    "\n[Peer]\nPublicKey = " + clientPublic + "\nPresharedKey = " + secret +
                    "\nEndpoint = 127.0.0.1:51829\nAllowedIPs = 192.0.2.2/32\n";
                peer.Configure(Profile.Parse(server), IPAddress.Loopback);
                peer.Enable();
                string peerPublic;
                peer.Inspect(out peerPublic);
                var request = new Request {
                    Command = "switch", Id = id, ExpectedId = id,
                    Config = config.Replace(placeholder, peerPublic).Replace("[Peer]", "ListenPort = 51829\n[Peer]") +
                        "PresharedKey = " + secret + "\nPersistentKeepalive = 2\n"
                };
                var status = Protocol.Send(request);
                Assert(status.State == "on", "Could not switch to loopback peer. " + status.Error);
                DateTime until = DateTime.UtcNow.AddSeconds(25);
                do
                {
                    Thread.Sleep(1000);
                    status = Protocol.Send(new Request { Command = "status" });
                } while (!status.Connected && DateTime.UtcNow < until);
                Assert(status.Connected, "WireGuardNT loopback handshake failed.");
                Assert(status.Sent > 0 && status.Received > 0 && status.Usage != null &&
                    status.Usage.TotalTx >= status.Sent && status.Usage.TotalRx >= status.Received, "WireGuardNT byte counters");
                Console.WriteLine("Local WireGuard peer handshake confirmed by the installed broker.");
            }
        }
    }
}
