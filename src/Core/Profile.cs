using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WGSplit
{
    internal sealed class Profile
    {
        public Guid Id;
        public string Name { get; set; }
        public string Config, Endpoint, Addresses, Routes, Dns;
        public bool Full;
        public string Direct;
        public const int Limit = 65536;
        public static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }

        static bool Number(string input, int min, int max)
        {
            int value;
            bool valid = int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out value)
                && value >= min && value <= max;
            return valid;
        }

        static bool IPv4(string value)
        {
            var parts = value.Split('.');
            bool valid = parts.Length == 4 && parts.All(p => Number(p, 0, 255) && (p.Length == 1 || p[0] != '0'));
            return valid;
        }

        static bool ValidHost(string host)
        {
            if (IPv4(host)) return true;
            bool valid = host.Length <= 253 && Regex.IsMatch(host, "[a-zA-Z]") &&
                host.TrimEnd('.').Split('.').All(p => Regex.IsMatch(p, @"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$"))
                && !host.EndsWith("..") && Uri.CheckHostName(host) == UriHostNameType.Dns;
            return valid;
        }

        static void Validate(string key, string value)
        {
            string error = "Invalid " + key + ".";
            switch (key)
            {
                case "PrivateKey": case "PublicKey": case "PresharedKey":
                    Check(Regex.IsMatch(value, @"^[a-zA-Z0-9+/]{43}=$"), error);
                    byte[] bytes = Convert.FromBase64String(value);
                    try { Check(bytes.Any(b => b != 0) && Convert.ToBase64String(bytes) == value, error); }
                    finally { Array.Clear(bytes, 0, bytes.Length); }
                    break;
                case "Address": case "AllowedIPs": case "DNS":
                    foreach (var part in value.Split(','))
                    {
                        string[] cidr = part.Trim().Split('/');
                        Check(!part.Contains(":"), "IPv6 is not supported. Use an IPv4 profile.");
                        Check(IPv4(cidr[0]), error + " Expected an IPv4 address.");
                        if (key == "DNS") Check(cidr.Length == 1, error);
                        else Check(cidr.Length == 2 && Number(cidr[1], key == "Address" ? 1 : 0, 32),
                            error + " Use CIDR notation, for example 10.0.0.1/32.");
                    }
                    break;
                case "Endpoint":
                    var pair = value.Split(':');
                    Check(pair.Length == 2 && ValidHost(pair[0]) && Number(pair[1], 1, 65535),
                        "Invalid Endpoint. Use an IPv4 address or host name followed by :port.");
                    break;
                case "ListenPort": case "PersistentKeepalive":
                    Check(Number(value, 0, 65535), error);
                    break;
                case "MTU":
                    Check(Number(value, 576, 65535), error);
                    break;
                default: throw new InvalidDataException("Unsupported setting. Scripts and custom routing directives are disabled.");
            }
        }

        public static Profile Parse(string raw)
        {
            Check(raw.Length <= Limit && Utf8.GetByteCount(raw) <= Limit, "Profile exceeds 64 KiB.");
            var fields = new Dictionary<string, string>();
            string[] allowed = null;
            var config = new StringBuilder();
            int section = 0;
            foreach (string original in raw.TrimStart('\uFEFF').Split('\n'))
            {
                string line = original.Split('#')[0].Trim();
                if (line.Length == 0) continue;
                Check(line.All(c => (c >= 32 && c <= 126) || c == '\t'), "Invalid character in configuration.");
                if (line.Equals("[Interface]", StringComparison.OrdinalIgnoreCase))
                {
                    Check(section == 0, "Expected one [Interface] before [Peer].");
                    section = 1;
                    allowed = new[] { "PrivateKey", "Address", "ListenPort", "MTU", "DNS" };
                    config.AppendLine("[Interface]");
                    continue;
                }
                if (line.Equals("[Peer]", StringComparison.OrdinalIgnoreCase))
                {
                    Check(section == 1, "Use a client configuration with one [Interface] and one [Peer].");
                    section = 2;
                    allowed = new[] { "PublicKey", "PresharedKey", "AllowedIPs", "Endpoint", "PersistentKeepalive" };
                    config.AppendLine("[Peer]");
                    continue;
                }
                int sep = line.IndexOf('=');
                Check(allowed != null && sep > 0, "Expected [Interface], [Peer] and key = value entries.");
                string key = allowed.FirstOrDefault(k => k.Equals(line.Substring(0, sep).Trim(), StringComparison.OrdinalIgnoreCase));
                Check(key != null, "Unknown or misplaced setting. Scripts and custom routing directives are disabled.");
                string value = line.Substring(sep + 1).Trim();
                // Dual default exports use our IPv4 tunnel and the external IPv6 firewall guard.
                if (key == "AllowedIPs" && value.Contains("::/0"))
                {
                    var pair = value.Split(',').Select(s => s.Trim()).ToArray();
                    if (pair.Length == 2 && pair.Contains("0.0.0.0/0") && pair.Contains("::/0"))
                        value = "0.0.0.0/0";
                }
                Validate(key, value);
                bool list = key == "Address" || key == "AllowedIPs" || key == "DNS";
                if (list) value = string.Join(", ", value.Split(',').Select(s => s.Trim()));
                if (fields.ContainsKey(key))
                {
                    Check(list, "Duplicate " + key + ".");
                    fields[key] += ", " + value;
                }
                else fields.Add(key, value);
                config.Append(key).Append(" = ").AppendLine(value);
            }
            foreach (var key in new[] { "PrivateKey", "Address", "PublicKey", "AllowedIPs", "Endpoint" })
                Check(fields.ContainsKey(key), "Missing " + key + ". Import a complete client .conf file.");
            Check(Utf8.GetByteCount(config.ToString()) <= Limit, "Profile exceeds 64 KiB.");
            var result = new Profile {
                Config = config.ToString(), Endpoint = fields["Endpoint"], Addresses = fields["Address"],
                Routes = fields["AllowedIPs"], Dns = fields.ContainsKey("DNS") ? fields["DNS"] : "System default",
                Full = fields["AllowedIPs"].Split(',').Any(c => c.Trim() == "0.0.0.0/0")
            };
            return result;
        }

        public static byte[] Read(string path, int max)
        {
            using (var file = File.OpenRead(path))
            {
                Check(file.Length > 0 && file.Length <= max, "Empty file or profile too large.");
                using (var reader = new BinaryReader(file))
                {
                    byte[] data = reader.ReadBytes((int)file.Length);
                    return data;
                }
            }
        }

        public static Profile Import(string path)
        {
            byte[] data = Read(path, Limit);
            try
            {
                var profile = Parse(Utf8.GetString(data));
                profile.Id = Guid.NewGuid();
                profile.Name = Path.GetFileNameWithoutExtension(path);
                Check(!string.IsNullOrWhiteSpace(profile.Name) && !profile.Name.Any(char.IsControl), "Invalid file name.");
                return profile;
            }
            finally { Array.Clear(data, 0, data.Length); }
        }
    }
}
