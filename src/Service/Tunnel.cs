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
        public const string Name = "WGSplit-781EC610";
        static WireGuardAdapter adapter;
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
                bool found = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wireguard.dll"));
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
                result.State = engine.Running ? "on" : "failed";
                return result;
            }
            if (adapter == null)
            {
                if (!Installed) result.State = "missing";
                return result;
            }
            result.Id = profileId;
            try
            {
                string unused;
                result.Handshake = adapter.Inspect(out unused, result);
                result.State = "on";
            }
            catch { result.State = "failed"; }
            return result;
        }

        public static void Stop()
        {
            if (engine != null) engine.Dispose();
            engine = null;
            if (adapter != null) adapter.Dispose();
            adapter = null;
            profileId = null;
        }

        public static void Start(Profile profile, RoutingPolicy policy, LocalNetworks lan, string id, ref string stage)
        {
            stage = "resolve the IPv4 endpoint";
            string host = profile.Endpoint.Split(':')[0];
            IPAddress endpoint;
            if (!IPAddress.TryParse(host, out endpoint))
                endpoint = Dns.GetHostAddresses(host).First(ip => ip.AddressFamily == AddressFamily.InterNetwork);
            if (policy != null)
            {
                stage = "prepare the TUN routing policy";
                var config = TunConfig.Create(profile, policy, lan, endpoint);
                stage = "start the TUN engine";
                engine = new TunEngine();
                engine.Start(config);
                profileId = id;
                return;
            }
            stage = "create the WireGuardNT adapter";
            adapter = new WireGuardAdapter(Name);
            profileId = id;
            stage = "configure the WireGuardNT peer";
            adapter.Configure(profile, endpoint);
            stage = "configure the IPv4 interface";
            AdapterNetwork.Prepare(adapter.Luid, profile, policy, lan, ref stage);
            stage = "activate WireGuardNT";
            adapter.Enable();
        }
    }
}
