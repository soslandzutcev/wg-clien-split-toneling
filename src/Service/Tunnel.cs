using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.ServiceProcess;

namespace WGSplit
{
    internal static class Tunnel
    {
        public const string Name = TunEngine.Name;
        static TunEngine engine;
        static string profileId;

        public static bool ForeignTunnel()
        {
            var services = ServiceController.GetServices();
            try
            {
                bool active = services.Any(s => s.ServiceName.StartsWith("WireGuardTunnel$", StringComparison.OrdinalIgnoreCase)
                    && s.Status != ServiceControllerStatus.Stopped);
                return active;
            }
            finally { foreach (var item in services) item.Dispose(); }
        }

        public static bool Installed
        {
            get
            {
                bool found = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sing-box.exe"));
                return found;
            }
        }

        public static Status Inspect()
        {
            var result = new Status();
            if (engine != null)
            {
                result.Id = profileId;
                result.Routed = true;
                engine.Health.Apply(result);
                result.State = engine.Running ? "on" : "failed";
                if (result.State == "on") engine.Traffic.Sample(result);
                return result;
            }
            if (!Installed) result.State = "missing";
            return result;
        }

        public static void Stop()
        {
            if (engine != null) engine.Dispose();
            engine = null;
            profileId = null;
        }

        public static void Start(Profile profile, RoutingPolicy policy, LocalNetworks lan, string id, ref string stage)
        {
            stage = "resolve the IPv4 endpoint";
            string host = profile.Endpoint.Split(':')[0];
            IPAddress endpoint;
            if (!IPAddress.TryParse(host, out endpoint))
                endpoint = Dns.GetHostAddresses(host).First(ip => ip.AddressFamily == AddressFamily.InterNetwork);
            stage = "find a Wi-Fi, Ethernet or Bluetooth route to the peer";
            string transport = IPAddress.IsLoopback(endpoint) ? null : DirectRoutes.PhysicalInterface(endpoint, lan);
            stage = "prepare the TUN routing policy";
            engine = new TunEngine();
            var config = TunConfig.Create(profile, policy, lan, endpoint, engine.Health, transport);
            stage = "start the TUN engine";
            try { engine.Start(config); }
            catch
            {
                string reason = engine.Health.Warning;
                if (reason != null) stage += ". " + reason.TrimEnd('.');
                throw;
            }
            profileId = id;
        }
    }
}
