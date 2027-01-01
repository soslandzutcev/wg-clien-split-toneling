using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace WGSplit
{
    internal static partial class Tests
    {
        static int count;
        static void Assert(bool valid, string description)
        {
            if (!valid) throw new Exception(description);
            count++;
        }

        static string Key()
        {
            byte[] data = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(data);
            string key = Convert.ToBase64String(data);
            return key;
        }

        static void Reject(string text)
        {
            try { Profile.Parse(text); }
            catch (InvalidDataException ex)
            {
                Assert(!ex.Message.Contains("PrivateKey ="), "Unexpected sensitive error");
                return;
            }
            throw new Exception("Invalid profile accepted.");
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length == 1 && args[0] == "--probe-release")
                {
                    ProbeRelease();
                    return 0;
                }
                if (args.Length == 1 && args[0] == "--route-baseline")
                {
                    RouteBaseline();
                    return 0;
                }
                if (args.Length == 1 && args[0] == "--installed")
                {
                    InstalledTests();
                    return 0;
                }
                string key = Key();
                string config = "[Interface]\nAddress = 10.7.0.2/32\nPrivateKey = " + key +
                    "\nDNS = 10.7.0.1\n# comment\n[Peer]\nPublicKey=" + Key() +
                    "\nEndpoint = example.org:51820\nAllowedIPs = 0.0.0.0/0\nPersistentKeepalive = 25\n";
                var p = Profile.Parse(config);
                p.Id = Guid.NewGuid();
                p.Name = "Office";
                Assert(p.Full && p.Endpoint == "example.org:51820", "Valid profile");
                Assert(Profile.Parse(p.Config).Config == p.Config, "Stable round trip");
                Assert(!p.Config.Contains("comment"), "Comments removed");
                Assert(!Profile.Parse(config.Replace("0.0.0.0/0", "10.0.0.0/8, 192.168.1.0/24")).Full, "Split routes");
                foreach (var bad in new[] { "PostUp = whoami", "PreDown = test", "Table = off", "[Peer]",
                    "AllowedIPs = ::/0", "Endpoint = host:80", "AllowedIPs = 256.0.0.1/32", "AllowedIPs = 1.2.3.4/33" })
                    Reject(config + bad);
                var dual = Profile.Parse(config.Replace("0.0.0.0/0", "0.0.0.0/0, ::/0"));
                Assert(dual.Full && dual.Config == p.Config, "Dual defaults use IPv4 with external IPv6 blocked");
                Reject(config.Replace("0.0.0.0/0", "10.0.0.0/8, ::/0"));
                Reject(config.Replace("51820", "65536"));
                Reject(config.Replace("example.org", "127.1"));
                Reject(config.Replace(key, "INVALID"));
                Reject(config.Replace(key, Convert.ToBase64String(new byte[32])));
                Reject(config.Replace("10.7.0.2/32", "::1/128"));
                Reject(config.Replace("[Peer]", ""));
                Reject(new string('x', Profile.Limit + 1));
                var request = new Request { Command = "connect", Id = p.Id.ToString("N"), Config = p.Config };
                using (var stream = new MemoryStream())
                {
                    Protocol.Write(stream, request);
                    Protocol.Write(stream, new Status { State = "on", Handshake = 42 });
                    stream.Position = 0;
                    var copy = Protocol.Read<Request>(stream, 1000);
                    var status = Protocol.Read<Status>(stream, 1000);
                    Assert(copy.Id == request.Id && copy.Config == p.Config && copy.Version == 1, "Request frame");
                    Assert(status.Active && status.Handshake == 42, "Status frame");
                }
                using (var invalid = new MemoryStream(BitConverter.GetBytes(int.MaxValue)))
                {
                    try { Protocol.Read<Request>(invalid, 1000); throw new Exception("Oversized frame accepted"); }
                    catch (InvalidDataException) { count++; }
                }
                var data = WireGuardAdapter.Encode(p, System.Net.IPAddress.Loopback);
                Assert(data.Length == 240 && data[72] == 1 && data[152] == 25 && data[156] == 2 &&
                    data[158] == 202 && data[159] == 108 && data[160] == 127 && data[232] == 2, "WireGuardNT layout");
                Array.Clear(data, 0, data.Length);
                var vault = new Vault(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-vault"));
                try
                {
                    vault.Save(p);
                    PolicyTests(p, vault);
                    Assert(vault.Load(p.Id).Config == p.Config, "Vault round trip");
                    Assert(!File.ReadAllText(vault.PathFor(p.Id)).Contains(key), "No clear text key");
                }
                finally { File.Delete(vault.PathFor(p.Id)); }
                UpdateTests();
                TrafficTests();
                DesktopTests(p);
                Console.WriteLine("Passed {0} checks.", count);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        static partial void DesktopTests(Profile profile);
    }
}
