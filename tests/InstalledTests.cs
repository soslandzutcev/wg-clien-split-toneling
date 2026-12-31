using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Linq;
using System.Threading;

namespace WGSplit
{
    internal static partial class Tests
    {
        static void InstalledTests()
        {
            Assert(Environment.GetEnvironmentVariable("WG_TEST_ENV") == "github-hosted", "Requires disposable CI");
            var initial = Protocol.Send(new Request { Command = "status" });
            Assert(initial.State == "off", "Expected standalone driver library and idle broker.");
            Console.WriteLine("Installed broker answered the status query.");

            string placeholder = Key();
            string config = "[Interface]\nAddress = 192.0.2.2/32\nPrivateKey = " + Key() +
                "\n[Peer]\nPublicKey = " + placeholder + "\nEndpoint = 127.0.0.1:51828\nAllowedIPs = 192.0.2.1/32\n";
            string id = Guid.NewGuid().ToString("N");
            var request = new Request { Command = "connect", Id = id, Config = config };
            var active = Protocol.Send(request);
            Assert(active.State == "on" && active.Id == id, "Connect failed. " + active.State + " " + active.Error);
            Assert(active.Handshake == 0, "No peer should be listening.");
            Assert(SpinWait.SpinUntil(() => NetworkInterface.GetAllNetworkInterfaces()
                .Any(n => n.Name == Tunnel.Name && n.GetIPProperties().UnicastAddresses
                .Any(a => a.Address.ToString() == "192.0.2.2")), 10000), "Missing WireGuardNT address");
            Console.WriteLine("WireGuardNT adapter and IPv4 address verified.");
            CheckHandshake(config, placeholder, id);
            var stale = Protocol.Send(new Request { Command = "disconnect", ExpectedId = "stale" });
            Assert(stale.Active && stale.Error.Length > 0, "Stale request accepted.");
            request.Command = "switch";
            request.ExpectedId = id;
            request.Id = Guid.NewGuid().ToString("N");
            request.Config = config.Replace("192.0.2.2", "192.0.2.3");
            var next = Protocol.Send(request);
            Assert(next.State == "on" && next.Id == request.Id, "Switch failed. " + next.Error);
            var denied = Protocol.Send(new Request { Command = "forget", Id = request.Id, ExpectedId = id });
            Assert(denied.Active && denied.Id == request.Id && denied.Error.Length > 0, "Removal requires matching active profile");
            var inactive = Protocol.Send(new Request { Command = "forget", Id = Guid.NewGuid().ToString("N") });
            Assert(inactive.Active && inactive.Id == request.Id && inactive.Error.Length == 0, "Inactive removal keeps tunnel");
            var stopped = Protocol.Send(new Request { Command = "forget", Id = request.Id, ExpectedId = request.Id });
            Assert(stopped.State == "off", "Disconnect failed. " + stopped.Error);
            var other = Protocol.Send(new Request { Command = "status", Id = Guid.NewGuid().ToString("N") });
            Assert(other.Usage != null && other.Usage.TotalRx == 0 && other.Usage.TotalTx == 0, "Fresh profile starts empty");
            var saved = Protocol.Send(new Request { Command = "status", Id = id });
            Assert(saved.Usage != null && saved.Usage.TotalRx > 0 && saved.Usage.TotalTx > 0 &&
                saved.Received == 0 && saved.Sent == 0, "Profile totals survive switching and disconnection");
            Protocol.Send(new Request { Command = "forget", Id = id });
            var empty = Protocol.Send(new Request { Command = "status", Id = id });
            Assert(empty.Usage.TotalTx == 0 && empty.Usage.TotalRx == 0, "Profile removal clears traffic");
            Console.WriteLine("Switch and disconnect verified.");
            InstalledPolicyTests(config);
            request.Command = "connect";
            Assert(Protocol.Send(request).Active, "Could not reconnect before uninstall.");
        }
    }
}
