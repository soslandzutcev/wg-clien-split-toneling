using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Web.Script.Serialization;

namespace WGSplit
{
    internal static class TunConfig
    {
        static string Format(RoutingPolicy.Prefix p)
        {
            var bytes = BitConverter.GetBytes(IPAddress.HostToNetworkOrder((int)p.Network));
            string cidr = new IPAddress(bytes) + "/" + p.Length;
            return cidr;
        }

        static void AddPrefixes(List<object> rules, IEnumerable<RoutingPolicy.Prefix> prefixes, string outbound)
        {
            var cidrs = prefixes.Select(Format).ToArray();
            if (cidrs.Length > 0) rules.Add(new { ip_cidr = cidrs, action = "route", outbound });
        }

        public static string Create(Profile profile, RoutingPolicy policy, LocalNetworks lan, IPAddress endpoint)
        {
            var fields = profile.Config.Split('\n').Where(line => line.Contains(" = "))
                .Select(line => line.Trim().Split(new[] { " = " }, 2, StringSplitOptions.None))
                .GroupBy(pair => pair[0]).ToDictionary(group => group.Key, group => group.First()[1]);
            var peer = new Dictionary<string, object> {
                { "address", endpoint.ToString() }, { "port", int.Parse(profile.Endpoint.Split(':')[1]) },
                { "allowed_ips", new[] { "0.0.0.0/0" } }, { "public_key", fields["PublicKey"] }
            };
            if (fields.ContainsKey("PresharedKey")) peer.Add("pre_shared_key", fields["PresharedKey"]);
            if (fields.ContainsKey("PersistentKeepalive"))
                peer.Add("persistent_keepalive_interval", int.Parse(fields["PersistentKeepalive"]));
            int mtu = fields.ContainsKey("MTU") ? int.Parse(fields["MTU"]) : 1420;
            var wg = new {
                type = "wireguard", tag = "wg", system = false, mtu,
                address = profile.Addresses.Split(',').Select(a => a.Trim().Split('/')[0] + "/32").Distinct().ToArray(),
                private_key = fields["PrivateKey"], peers = new[] { peer },
                listen_port = fields.ContainsKey("ListenPort") ? int.Parse(fields["ListenPort"]) : 0
            };

            // Windows retains the more specific connected LAN routes. The two /1s capture other IPv4 traffic.
            var choices = new[] { "172.31.254.1", "10.254.254.1", "192.168.254.1", "198.18.254.1" };
            string address = choices.First(a => !lan.Contains(IPAddress.Parse(a)) &&
                !profile.Addresses.Contains(a) && !policy.Resolvers.Contains(IPAddress.Parse(a)));
            var tun = new {
                type = "tun", tag = "capture", interface_name = TunEngine.Name, stack = "gvisor",
                address = new[] { address + "/30" }, auto_route = true, strict_route = true, mtu,
                route_address = new[] { "0.0.0.0/1", "128.0.0.0/1" }, dns_mode = "hijack"
            };

            string fallback = policy.Rules.DefaultDirect ? "direct" : "wg";
            string exception = policy.Rules.DefaultDirect ? "wg" : "direct";
            var rules = new List<object> { new { port = 53, action = "hijack-dns" } };
            AddPrefixes(rules, policy.Exceptions, exception);
            AddPrefixes(rules, policy.DefaultPrefixes, fallback);
            var domains = policy.Rules.Routes.Where(r => r.Value != policy.Rules.DefaultDirect)
                .Select(r => "." + (r.Key == "GB" ? "uk" : r.Key.ToLowerInvariant())).ToArray();
            if (domains.Length > 0) rules.Add(new { domain_suffix = domains, action = "route", outbound = exception });

            var servers = policy.Resolvers.Select((ip, index) => new {
                type = "udp", tag = "dns" + index, server = ip.ToString(), detour = lan.Contains(ip) ? "direct" : "wg"
            }).ToArray();
            var config = new {
                log = new { disabled = true },
                endpoints = new[] { wg }, inbounds = new[] { tun },
                outbounds = new[] { new { type = "direct", tag = "direct" } },
                dns = new { servers, final = "dns0", strategy = "ipv4_only", reverse_mapping = true },
                route = new { auto_detect_interface = true, rules, final = fallback }
            };
            var serializer = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
            string json = serializer.Serialize(config);
            return json;
        }
    }
}
