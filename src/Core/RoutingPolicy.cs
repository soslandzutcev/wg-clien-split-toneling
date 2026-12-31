using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WGSplit
{
    internal sealed class RoutingPolicy
    {
        public struct Prefix
        {
            public uint Network;
            public byte Length;
        }

        public readonly Prefix[] Exceptions;
        readonly Prefix[] explicitDefault;
        public readonly CountryRules Rules;
        public readonly IPAddress[] Resolvers;
        public const int Limit = 20000;

        public const string Stub = "127.0.0.1";

        static uint Address(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            uint value = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
            return value;
        }

        static bool Contains(Prefix[] prefixes, IPAddress address)
        {
            uint value = Address(address);
            int left = 0, right = prefixes.Length - 1;
            while (left <= right)
            {
                int i = left + (right - left) / 2;
                var prefix = prefixes[i];
                if (value < prefix.Network) right = i - 1;
                else if (value - prefix.Network >= (1u << (32 - prefix.Length))) left = i + 1;
                else return true;
            }
            return false;
        }

        public bool IsDirect(IPAddress ip)
        {
            bool direct = !Resolvers.Contains(ip) && (Rules.DefaultDirect != Contains(Exceptions, ip));
            return direct;
        }

        public bool HasExplicitRoute(IPAddress ip)
        {
            bool matched = Contains(Exceptions, ip) || Contains(explicitDefault, ip);
            return matched;
        }

        public static string LoadCountry(string csv)
        {
            if (new FileInfo(csv).Length > 128 * 1024 * 1024) throw new InvalidDataException("Country file exceeds 128 MiB.");
            var rows = File.ReadLines(csv).Where(line => line.EndsWith(",RU", StringComparison.Ordinal))
                .Select(line => line.Substring(0, line.Length - 3)).Take(Limit + 1);
            string result = string.Join("\n", rows);
            return result;
        }

        public RoutingPolicy(Profile profile, string direct)
        {
            if (profile.Routes != "0.0.0.0/0" || profile.Dns == "System default")
                throw new InvalidDataException("Country routing needs AllowedIPs = 0.0.0.0/0 and explicit IPv4 DNS servers.");
            if (string.IsNullOrEmpty(direct) || direct.Length > 420000)
                throw new InvalidDataException("Missing or oversized country data.");
            Resolvers = profile.Dns.Split(',').Select(s => IPAddress.Parse(s.Trim())).Distinct().ToArray();
            if (Resolvers.Length > 4 || Resolvers.Any(IPAddress.IsLoopback))
                throw new InvalidDataException("Select up to four non-loopback IPv4 DNS servers.");
            Rules = CountryRules.Read(direct);
            explicitDefault = new Prefix[0];
            if (direct.StartsWith(CountryRules.Header, StringComparison.Ordinal))
            {
                var exceptions = Rules.Routes.Where(r => r.Value != Rules.DefaultDirect).Select(r => Country.All[r.Key]).ToList();
                if (exceptions.Sum(c => c.Count) > CountryRules.Limit)
                    throw new InvalidDataException("Too many country routes. Change the default or remove a country.");
                Exceptions = exceptions.SelectMany(c => c.Networks()).OrderBy(p => p.Network).ToArray();
                explicitDefault = Rules.Routes.Where(r => r.Value == Rules.DefaultDirect)
                    .SelectMany(r => Country.All[r.Key].Networks()).OrderBy(p => p.Network).ToArray();
                return;
            }

            var prefixes = new List<Prefix>();
            foreach (var line in direct.Split('\n'))
            {
                string[] fields = line.Split('/');
                byte bits;
                IPAddress ip;
                if (prefixes.Count >= Limit || fields.Length != 2 || !IPAddress.TryParse(fields[0], out ip)
                    || ip.AddressFamily != AddressFamily.InterNetwork || ip.ToString() != fields[0]
                    || !byte.TryParse(fields[1], out bits) || bits < 8 || bits > 32
                    || !Public(ip) || (Address(ip) & ((1u << (32 - bits)) - 1)) != 0)
                    throw new InvalidDataException("Invalid country prefix or too many routes.");
                prefixes.Add(new Prefix { Network = Address(ip), Length = bits });
            }
            Exceptions = prefixes.OrderBy(p => p.Network).ToArray();
            ulong end = 0, total = 0;
            foreach (var prefix in Exceptions)
            {
                uint size = 1u << (32 - prefix.Length);
                if (prefix.Network < end) throw new InvalidDataException("Overlapping country prefixes.");
                end = (ulong)prefix.Network + size;
                total += size;
            }
            if (total > 100000000) throw new InvalidDataException("Country coverage exceeds the safety limit.");
        }

        public static bool Public(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            bool valid = b.Length == 4 && b[0] > 0 && b[0] < 224 && b[0] != 10 && b[0] != 127 &&
                !(b[0] == 169 && b[1] == 254) && !(b[0] == 192 && b[1] == 168) &&
                !(b[0] == 172 && b[1] >= 16 && b[1] < 32) && !(b[0] == 100 && b[1] >= 64 && b[1] < 128);
            return valid;
        }

        // Two /1 routes keep IPv4 coverage while allowing Windows to honor more specific direct routes.
        public string TunnelConfig(Profile p)
        {
            var result = new StringBuilder();
            bool dns = false;
            foreach (string row in p.Config.Split('\n'))
            {
                string line = row.Trim();
                if (line == "[Interface]" && Rules.DefaultDirect) line += "\r\nTable = off";
                if (line.StartsWith("AllowedIPs = "))
                {
                    line = "AllowedIPs = 0.0.0.0/1, 128.0.0.0/1";
                    if (!Rules.DefaultDirect) line += ", " + string.Join(", ", Resolvers.Select(ip => ip + "/32"));
                }
                if (line.StartsWith("DNS = "))
                {
                    if (dns) continue;
                    line = "DNS = " + Stub;
                    dns = true;
                }
                if (line.Length > 0) result.AppendLine(line);
            }
            string config = result.ToString();
            return config;
        }
    }
}
