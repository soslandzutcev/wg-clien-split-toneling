using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;

namespace WGSplit
{
    internal static partial class Tests
    {
        static void LocalNetworkTests(Profile p)
        {
            Assert(LocalNetworks.Eligible(NetworkInterfaceType.Unknown, 10, false, false), "Bluetooth PAN physical medium");
            Assert(LocalNetworks.Eligible(NetworkInterfaceType.Wireless80211, 0, true, false), "Wi-Fi without gateway");
            Assert(LocalNetworks.Eligible(NetworkInterfaceType.Ethernet, 14, true, false), "Ethernet without gateway");
            Assert(!LocalNetworks.Eligible(NetworkInterfaceType.Tunnel, 0, false, false) &&
                !LocalNetworks.Eligible(NetworkInterfaceType.Ethernet, 0, false, false), "Exclude tunnels and virtual Ethernet");
            var lan = new LocalNetworks();
            lan.Add(2, IPAddress.Parse("192.168.5.4"), IPAddress.Parse("255.255.255.0"));
            lan.Add(7, IPAddress.Parse("10.7.0.4"), IPAddress.Parse("255.255.255.240"));
            Assert(lan.Contains(IPAddress.Parse("10.7.0.1"), 7) && !lan.Contains(IPAddress.Parse("10.7.0.1"), 2),
                "Match the correct interface");
            Assert(!lan.Contains(IPAddress.Parse("10.7.0.16")) && !lan.Contains(IPAddress.Parse("172.16.0.1")),
                "Remote private addresses stay eligible for VPN");
            Assert(lan.Overrides("192.168.5.99/24") && lan.Overrides("192.168.5.99/32") &&
                !lan.Overrides("192.168.0.0/16"), "Preserve more specific connected routes");
            var split = Profile.Parse(p.Config.Replace("0.0.0.0/0",
                "192.168.5.2/32, 192.168.5.0/24, 10.7.0.0/28, 10.7.0.16/28, 172.16.10.0/24"));
            var routes = AdapterNetwork.TunnelRoutes(split, null, lan);
            Assert(routes.SequenceEqual(new[] { "10.7.0.16/28", "172.16.10.0/24" }), "Exclude only LAN destinations");
            var policy = new RoutingPolicy(p, "countries/1|vpn|IS=direct");
            Assert(!AdapterNetwork.TunnelRoutes(p, policy, lan).Contains("10.7.0.1/32"), "On-link DNS stays local");
            Assert(lan.Overrides(0xC0A80580, 25) && !lan.Overrides(0xC0A80600, 24), "Country prefix overlap");
            LocalNetworks.Capture();
        }

        static void PolicyTests(Profile p, Vault vault)
        {
            LocalNetworkTests(p);
            string ranges = "203.0.113.0/24\n192.0.2.128/25";
            var policy = new RoutingPolicy(p, ranges);
            Assert(policy.IsDirect(IPAddress.Parse("192.0.2.128")), "CIDR lower boundary");
            Assert(!policy.IsDirect(IPAddress.Parse("192.0.2.127")), "Outside CIDR");
            Assert(policy.IsDirect(IPAddress.Parse("203.0.113.255")), "CIDR upper boundary");
            Assert(!policy.IsDirect(IPAddress.Parse("203.0.114.0")), "Outside CIDR");
            Assert(policy.Rules.HostIsDirect("Example.RU.") && !policy.Rules.HostIsDirect("notru.com"), "Suffix match");
            var routes = AdapterNetwork.TunnelRoutes(p, policy, new LocalNetworks());
            Assert(routes.Contains("0.0.0.0/1") && routes.Contains("128.0.0.0/1") &&
                routes.Contains("10.7.0.1/32") && p.Full, "Session-only routes and resolver");
            foreach (string invalid in new[] { "", "0.0.0.0/0", "127.0.0.1/32", "203.0.113.1/24", ranges + "\n203.0.113.0/25" })
            {
                try { new RoutingPolicy(p, invalid); throw new Exception("Invalid policy accepted."); }
                catch (InvalidDataException) { count++; }
            }
            p.Direct = ranges;
            vault.Update(p);
            Assert(vault.Load(p.Id).Direct == ranges, "Encrypted routing policy");
            Assert(CountryRules.Read(vault.Load(p.Id).Direct).Routes["RU"], "Read legacy RU routes");
            var rules = new CountryRules();
            rules.Routes["RU"] = true;
            rules.Routes["IS"] = false;
            p.Direct = rules.Save();
            vault.Update(p);
            var first = new RoutingPolicy(p, vault.Load(p.Id).Direct);
            var ru = IPAddress.Parse("2.26.8.12");
            var iceland = IPAddress.Parse("2.56.243.18");
            Assert(first.IsDirect(ru) && !first.IsDirect(iceland), "IPv4 country routes");
            Assert(!first.IsDirect(IPAddress.Parse("203.0.113.1")), "Default VPN");
            rules.DefaultDirect = true;
            var second = new RoutingPolicy(p, rules.Save());
            Assert(second.IsDirect(ru) && !second.IsDirect(iceland), "VPN exception");
            Assert(second.IsDirect(IPAddress.Parse("203.0.113.1")) && !second.IsDirect(second.Resolvers[0]), "DNS forced through VPN");
            Assert(second.Rules.HostIsDirect("a.ru") && !second.Rules.HostIsDirect("a.is"), "Country DNS");
            Assert(AdapterNetwork.TunnelRoutes(p, second, new LocalNetworks()).Length == 0, "Direct default suppresses WireGuard routes");
            Assert(Country.All.Count == 250 && Country.All["US"].Count > 20000, "Embedded country database");
            foreach (var invalid in new[] { "countries/1|vpn|", "countries/1|vpn|XX=vpn", "countries/1|vpn|IS=vpn,IS=direct", "countries/1|vpn|IS=invalid" })
            {
                try { CountryRules.Read(invalid); throw new Exception("Invalid country rule accepted."); }
                catch (InvalidDataException) { count++; }
            }
            p.Direct = null;
            byte[] query = {0, 9, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 1, 97, 2, 114, 117, 0, 0, 1, 0, 1};
            byte[] answer = query.Concat(new byte[] {192, 12, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 192, 0, 2, 6}).ToArray();
            answer[2] = 129;
            answer[7] = 1;
            bool matched = false;
            PolicyDns.Classify(query, answer, policy.Rules.HostIsDirect, (ip, ttl, direct) => matched = ip.ToString() == "192.0.2.6" && ttl == 60 && direct);
            Assert(matched, "Direct DNS path before reply");
            answer[23] = 22;
            try { PolicyDns.Classify(query, answer, policy.Rules.HostIsDirect, delegate {}); throw new Exception("Cyclic DNS pointer"); }
            catch (InvalidDataException) { count++; }
            string csv = Path.Combine("workfiles", "server-country-ipv4-cidr.csv");
            if (File.Exists(csv))
            {
                var country = new RoutingPolicy(p, RoutingPolicy.LoadCountry(csv));
                Assert(country.Exceptions.Length > 1000, "Local country list");
                Console.WriteLine("Validated {0} RU prefixes offline.", country.Exceptions.Length);
            }
        }

        static void RouteBaseline()
        {
            Assert(Environment.GetEnvironmentVariable("LAB_HOST") == "github-hosted" &&
                Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "Requires disposable CI");
            int count = Country.All["RU"].Count;
            var generated = Enumerable.Range(1, count).Select(i => "198.18." + (i / 256) + "." + (i % 256) + "/32");
            var profile = new Profile { Routes = "0.0.0.0/0", Dns = "1.1.1.1" };
            var plan = new RoutingPolicy(profile, string.Join("\n", generated));
            using (var staged = new DirectRoutes(plan, LocalNetworks.Capture()))
            {
                staged.Stage();
                Console.WriteLine("Ready");
                Console.ReadLine();
            }
        }

        static void InstalledPolicyTests(string config)
        {
            var local = LocalNetworks.Capture();
            var gateway = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.Supports(NetworkInterfaceComponent.IPv4))
                .SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address)
                .First(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && local.Contains(ip));
            var remote = new[] { "10.77.88.99", "172.22.33.44", "192.168.203.4" }
                .Select(IPAddress.Parse).First(ip => !local.Contains(ip));
            var isolated = new Request { Command = "connect", Id = Guid.NewGuid().ToString("N"),
                Config = config.Replace("192.0.2.1/32", gateway + "/32, " + remote + "/32") };
            var isolatedState = Protocol.Send(isolated);
            try
            {
                Assert(isolatedState.State == "on", "Split LAN test: " + isolatedState.Error);
                Assert(!DirectRoutes.UsesTunnel(gateway) && DirectRoutes.UsesTunnel(remote),
                    "An explicit gateway /32 stays local while a remote private /32 uses WireGuard");
            }
            finally { Protocol.Send(new Request { Command = "disconnect", ExpectedId = isolated.Id }); }
            var generated = Enumerable.Range(1, 12000).Select(i => "198.18." + (i / 256) + "." + (i % 256) + "/32");
            var sample = Profile.Parse(config.Replace("192.0.2.1/32", "0.0.0.0/0").Replace("[Peer]", "DNS = 1.1.1.1\n[Peer]"));
            var plan = new RoutingPolicy(sample, string.Join("\n", generated));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using (var staged = new DirectRoutes(plan, LocalNetworks.Capture()))
            {
                staged.Stage();
                Console.WriteLine("Staged 12000 synthetic routes in {0} ms.", watch.ElapsedMilliseconds);
            }
            Console.WriteLine("Staged and removed 12000 routes in {0} ms.", watch.ElapsedMilliseconds);
            var id = Guid.NewGuid().ToString("N");
            var request = new Request { Command = "connect", Id = id,
                Config = config.Replace("192.0.2.1/32", "0.0.0.0/0").Replace("[Peer]", "DNS = 1.1.1.1\n[Peer]"),
                Direct = "countries/1|vpn|IS=direct" };
            request.Config = request.Config.Replace("DNS = 1.1.1.1", "DNS = " + gateway + ", 1.1.1.1");
            var status = Protocol.Send(request);
            try
            {
                Assert(status.Routed && status.State == "on", "Could not activate direct routes. " + status.Error);
                Assert(!DirectRoutes.UsesTunnel(gateway) && DirectRoutes.UsesTunnel(remote), "VPN default with local DNS");
                Assert(DirectRoutes.UsesTunnel(IPAddress.Parse("1.1.1.1")), "VPN route");
                Assert(!DirectRoutes.UsesTunnel(IPAddress.Parse("2.56.243.18")), "Direct country route");
                Assert(DirectRoutes.UsesTunnel(IPAddress.Parse("203.0.113.1")), "Default VPN route");
                request.Command = "switch";
                request.ExpectedId = id;
                request.Direct = "countries/1|direct|IS=vpn";
                status = Protocol.Send(request);
                Assert(status.Routed && status.State == "on", "Could not activate VPN country routes. " + status.Error);
                Assert(!DirectRoutes.UsesTunnel(gateway), "Local DNS with direct default");
                Assert(DirectRoutes.UsesTunnel(IPAddress.Parse("1.1.1.1")), "Remote DNS must stay on VPN");
                Assert(DirectRoutes.UsesTunnel(IPAddress.Parse("2.56.243.18")), "VPN country route");
                Assert(!DirectRoutes.UsesTunnel(IPAddress.Parse("203.0.113.1")), "Default direct route");
            }
            finally
            {
                var disconnected = Protocol.Send(new Request { Command = "disconnect", ExpectedId = id });
                Assert(disconnected.State == "off", "Could not release routes.");
            }
            Console.WriteLine("Direct and VPN paths verified on Windows.");
        }
    }
}
