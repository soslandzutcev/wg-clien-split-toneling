using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace WGSplit
{
    internal sealed class Country
    {
        public readonly string Code, Name;
        public readonly int Count;
        readonly long offset;

        Country(BinaryReader source)
        {
            Code = source.ReadString();
            Count = source.ReadInt32();
            offset = source.BaseStream.Position;
            source.BaseStream.Seek(Count * 5, SeekOrigin.Current);
            try { Name = new RegionInfo(Code).EnglishName; }
            catch (ArgumentException) { Name = Code == "XK" ? "Kosovo" : Code; }
        }

        public override string ToString()
        {
            string label = Name + " (" + Code + ")";
            return label;
        }

        static BinaryReader Open()
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("countries.bin");
            var reader = new BinaryReader(stream);
            return reader;
        }

        public IEnumerable<RoutingPolicy.Prefix> Networks()
        {
            using (var reader = Open())
            {
                reader.BaseStream.Position = offset;
                for (int i = 0; i < Count; ++i)
                    yield return new RoutingPolicy.Prefix { Network = reader.ReadUInt32(), Length = reader.ReadByte() };
            }
        }

        static Dictionary<string, Country> Read()
        {
            using (var source = Open())
            {
                var result = new Dictionary<string, Country>();
                int count = source.ReadInt32();
                for (int i = 0; i < count; ++i)
                {
                    var item = new Country(source);
                    result.Add(item.Code, item);
                }
                return result;
            }
        }

        public static readonly Dictionary<string, Country> All = Read();
    }

    internal sealed class CountryRules
    {
        public const string Header = "countries/1|";
        public const int Limit = 150000;
        public bool DefaultDirect;
        public readonly SortedDictionary<string, bool> Routes = new SortedDictionary<string, bool>(StringComparer.Ordinal);

        public static CountryRules Read(string value)
        {
            var rules = new CountryRules();
            if (value == null) return rules;
            if (!value.StartsWith(Header, StringComparison.Ordinal))
            {
                // Older profiles contain a literal RU prefix list. Preserve it until the user saves changes.
                rules.Routes.Add("RU", true);
                return rules;
            }
            string[] parts = value.Substring(Header.Length).Split('|');
            if (parts.Length != 2 || value.Length > 4096) throw new InvalidDataException("Invalid country rules.");
            rules.DefaultDirect = IsDirect(parts[0]);
            foreach (var item in parts[1].Split(','))
            {
                var pair = item.Split('=');
                if (pair.Length != 2 || !Country.All.ContainsKey(pair[0]) || rules.Routes.ContainsKey(pair[0]))
                    throw new InvalidDataException("Invalid or duplicate country.");
                rules.Routes.Add(pair[0], IsDirect(pair[1]));
            }
            return rules;
        }

        static bool IsDirect(string text)
        {
            if (text == "direct") return true;
            if (text == "vpn") return false;
            throw new InvalidDataException("Invalid country action.");
        }

        public string Save()
        {
            if (Routes.Count == 0) throw new InvalidDataException("Add a country or choose Use profile routes.");
            var rows = Routes.Select(pair => pair.Key + "=" + (pair.Value ? "direct" : "vpn"));
            string data = Header + (DefaultDirect ? "direct" : "vpn") + "|" + string.Join(",", rows);
            return data;
        }

        public bool HostIsDirect(string name)
        {
            string host = name.TrimEnd('.');
            int dot = host.LastIndexOf('.');
            string code = dot > 0 ? host.Substring(dot + 1).ToUpperInvariant() : "";
            if (code == "UK") code = "GB";
            bool direct;
            if (!Routes.TryGetValue(code, out direct)) direct = DefaultDirect;
            return direct;
        }

        public string Summary()
        {
            string text = string.Join("  ·  ", Routes.Take(3).Select(r => r.Key + (r.Value ? " direct" : " VPN")));
            if (Routes.Count > 3) text += " +" + (Routes.Count - 3);
            text += DefaultDirect ? "  ·  Other direct" : "  ·  Other VPN";
            return text;
        }
    }
}
