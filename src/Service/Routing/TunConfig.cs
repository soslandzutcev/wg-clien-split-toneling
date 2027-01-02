using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.IO;
using System.Web.Script.Serialization;

namespace WGSplit
{
    internal static class TunConfig
    {
        static string Normalize(string cidr)
        {
            var parts = cidr.Split('/');
            int length = int.Parse(parts[1]);
            var bytes = IPAddress.Parse(parts[0]).GetAddressBytes();
            for (int bit = length; bit < 32; bit++) bytes[bit / 8] &= (byte)~(128 >> (bit % 8));
            string value = new IPAddress(bytes) + "/" + length;
            return value;
        }

        internal static string[] CaptureRoutes(Profile profile, LocalNetworks lan)
        {
            var routes = profile.Full ? new[] { "0.0.0.0/1", "128.0.0.0/1" } :
                profile.Routes.Split(',').Select(s => Normalize(s.Trim()))
                    .Where(s => !lan.Overrides(s)).Distinct().ToArray();
            return routes;
        }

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

        public static string Create(Profile profile, RoutingPolicy policy, LocalNetworks lan, IPAddress endpoint, TunDiagnostics health = null, string transport = null)
        {
            var fields = profile.Config.Split('\n').Where(line => line.Contains(" = "))
                .Select(line => line.Trim().Split(new[] { " = " }, 2, StringSplitOptions.None))
                .GroupBy(pair => pair[0]).ToDictionary(group => group.Key, group => group.First()[1]);
            var peer = new Dictionary<string, object> {
                { "address", endpoint.ToString() }, { "port", int.Parse(profile.Endpoint.Split(':')[1]) },
                { "allowed_ips", profile.Routes.Split(',').Select(s => Normalize(s.Trim())).Distinct().ToArray() },
                { "public_key", fields["PublicKey"] }
            };
            if (fields.ContainsKey("PresharedKey")) peer.Add("pre_shared_key", fields["PresharedKey"]);
            if (fields.ContainsKey("PersistentKeepalive"))
                peer.Add("persistent_keepalive_interval", int.Parse(fields["PersistentKeepalive"]));
            int mtu = fields.ContainsKey("MTU") ? int.Parse(fields["MTU"]) : 1420;
            var wg = new Dictionary<string, object> {
                { "type", "wireguard" }, { "tag", "wg" }, { "system", false }, { "mtu", mtu },
                { "address", profile.Addresses.Split(',').Select(a => a.Trim().Split('/')[0] + "/32").Distinct().ToArray() },
                { "private_key", fields["PrivateKey"] }, { "peers", new[] { peer } },
                { "listen_port", fields.ContainsKey("ListenPort") ? int.Parse(fields["ListenPort"]) : 0 }
            };
            if (IPAddress.IsLoopback(endpoint)) wg.Add("inet4_bind_address", IPAddress.Loopback.ToString());

            if (!IPAddress.IsLoopback(endpoint) && !string.IsNullOrEmpty(transport))
                wg.Add("bind_interface", transport);

            var capture = CaptureRoutes(profile, lan);
            if (capture.Length == 0) throw new InvalidDataException("Profile routes only cover directly connected networks.");
            var resolvers = profile.Dns == "System default" ? new IPAddress[0] :
                profile.Dns.Split(',').Select(s => IPAddress.Parse(s.Trim())).Distinct().ToArray();
            // The TUN interface itself uses a subnet separate from the peer's WireGuard addresses.
            var choices = new[] { "172.31.254.1", "10.254.254.1", "192.168.254.1", "198.18.254.1" };
            var assigned = profile.Addresses.Split(',').Select(a => IPAddress.Parse(a.Trim().Split('/')[0]));
            var reserved = assigned.Concat(resolvers).Concat(new[] { endpoint }).ToArray();
            string address = choices.FirstOrDefault(a => !reserved.Any(ip => Includes(a + "/30", ip)) &&
                !lan.Contains(IPAddress.Parse(a)) && !lan.Overrides(a + "/30"));
            if (address == null) throw new InvalidDataException("No TUN subnet available.");
            bool useDns = resolvers.Length > 0;
            var viaVpn = resolvers.Select(ip => !lan.Contains(ip) &&
                (policy != null || profile.Full || capture.Any(prefix => Includes(prefix, ip)))).ToArray();
            if (health != null) health.Configure(address, useDns && viaVpn[0], useDns, profile.Full, policy);
            var tun = new {
                type = "tun", tag = "capture", interface_name = TunEngine.Name, stack = "gvisor",
                address = new[] { address + "/30" }, auto_route = true, strict_route = useDns, mtu,
                route_address = capture, route_exclude_address = lan.Prefixes(),
                dns_mode = useDns ? "hijack" : "disabled"
            };

            string fallback = policy != null && policy.Rules.DefaultDirect ? "direct" : "wg";
            var rules = new List<object>();
            if (useDns) rules.Add(new { port = 53, action = "hijack-dns" });
            if (policy != null)
            {
                string exception = policy.Rules.DefaultDirect ? "wg" : "direct";
                AddPrefixes(rules, policy.Exceptions, exception);
                AddPrefixes(rules, policy.DefaultPrefixes, fallback);
                var domains = policy.Rules.Routes.Where(r => r.Value != policy.Rules.DefaultDirect)
                    .SelectMany(r => r.Key == "GB" ? new[] { ".gb", ".uk" } : new[] { "." + r.Key.ToLowerInvariant() }).ToArray();
                if (domains.Length > 0) rules.Add(new { domain_suffix = domains, action = "route", outbound = exception });
            }

            var config = new Dictionary<string, object> {
                { "log", new { level = "error" } },
                { "endpoints", new[] { wg } }, { "inbounds", new[] { tun } },
                { "outbounds", new[] { new { type = "direct", tag = "direct" } } },
            };
            var routing = new Dictionary<string, object> {
                { "auto_detect_interface", true }, { "rules", rules }, { "final", fallback }
            };
            if (useDns)
            {
                var servers = resolvers.Select((ip, index) => new {
                    type = "udp", tag = "dns" + index, server = ip.ToString(),
                    detour = viaVpn[index] ? "wg" : "direct"
                }).ToArray();
                config.Add("dns", new { servers, final = "dns0", strategy = "ipv4_only", reverse_mapping = policy != null });
                routing.Add("default_domain_resolver", "dns0");
            }
            config.Add("route", routing);
            var serializer = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
            string json = serializer.Serialize(config);
            return json;
        }

        static bool Includes(string cidr, IPAddress ip)
        {
            var parts = cidr.Split('/');
            var address = ip.GetAddressBytes();
            var network = IPAddress.Parse(parts[0]).GetAddressBytes();
            int length = int.Parse(parts[1]);
            for (int i = 0; i < length; i++)
                if (((address[i / 8] ^ network[i / 8]) & (128 >> (i % 8))) != 0) return false;
            return true;
        }
    }
}
