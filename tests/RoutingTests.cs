using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace WGSplit
{
    internal static partial class Tests
    {
        static void PolicyTests(Profile p, Vault vault)
        {
            string ranges = "203.0.113.0/24\n192.0.2.128/25";
            var policy = new RoutingPolicy(p, ranges);
            Assert(policy.IsDirect(IPAddress.Parse("192.0.2.128")), "CIDR lower boundary");
            Assert(!policy.IsDirect(IPAddress.Parse("192.0.2.127")), "Outside CIDR");
            Assert(policy.IsDirect(IPAddress.Parse("203.0.113.255")), "CIDR upper boundary");
            Assert(!policy.IsDirect(IPAddress.Parse("203.0.114.0")), "Outside CIDR");
            Assert(policy.Rules.HostIsDirect("Example.RU.") && !policy.Rules.HostIsDirect("notru.com"), "Suffix match");
            var routes = AdapterNetwork.TunnelRoutes(p, policy);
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
            Assert(AdapterNetwork.TunnelRoutes(p, second).Length == 0, "Direct default suppresses WireGuard routes");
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

        static void InstalledPolicyTests(string config)
        {
            var generated = Enumerable.Range(1, 12000).Select(i => "198.18." + (i / 256) + "." + (i % 256) + "/32");
            var sample = Profile.Parse(config.Replace("192.0.2.1/32", "0.0.0.0/0").Replace("[Peer]", "DNS = 1.1.1.1\n[Peer]"));
            var plan = new RoutingPolicy(sample, string.Join("\n", generated));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using (var staged = new DirectRoutes(plan))
            {
                staged.Stage();
                Console.WriteLine("Staged 12000 synthetic routes in {0} ms.", watch.ElapsedMilliseconds);
            }
            Console.WriteLine("Staged and removed 12000 routes in {0} ms.", watch.ElapsedMilliseconds);
            var id = Guid.NewGuid().ToString("N");
            var request = new Request { Command = "connect", Id = id,
                Config = config.Replace("192.0.2.1/32", "0.0.0.0/0").Replace("[Peer]", "DNS = 1.1.1.1\n[Peer]"),
                Direct = "countries/1|vpn|IS=direct" };
            var status = Protocol.Send(request);
            try
            {
                Assert(status.Routed && status.State == "on", "Could not activate direct routes. " + status.Error);
                Assert(DirectRoutes.UsesTunnel(IPAddress.Parse("1.1.1.1")), "VPN route");
                Assert(!DirectRoutes.UsesTunnel(IPAddress.Parse("2.56.243.18")), "Direct country route");
                Assert(DirectRoutes.UsesTunnel(IPAddress.Parse("203.0.113.1")), "Default VPN route");
                request.Command = "switch";
                request.ExpectedId = id;
                request.Direct = "countries/1|direct|IS=vpn";
                status = Protocol.Send(request);
                Assert(status.Routed && status.State == "on", "Could not activate VPN country routes. " + status.Error);
                Assert(DirectRoutes.UsesTunnel(IPAddress.Parse("1.1.1.1")), "DNS must stay on VPN");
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
