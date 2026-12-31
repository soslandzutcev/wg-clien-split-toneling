using System;
using System.IO;
using System.Threading;

namespace WGSplit
{
    internal sealed class TrafficController
    {
        static readonly string Marker = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "routing.active");
        DirectRoutes routes;
        PolicyDns dns;

        public void Recover()
        {
            if (File.Exists(Marker)) Stop();
        }

        public void Stop()
        {
            if (dns != null) { dns.Dispose(); dns = null; }
            Tunnel.Stop();
            if (routes != null) { routes.Dispose(); routes = null; }
            if (File.Exists(Marker))
            {
                DirectRoutes.Recover();
                Ipv6Guard.Remove();
                File.Delete(Marker);
            }
        }

        Status Inspect()
        {
            var status = Tunnel.Inspect();
            if (routes != null && (!status.Active || status.State == "failed" || !routes.IsAvailable()))
            {
                Stop();
                status = new Status { Error = "The tunnel or direct gateway changed. Reconnect to restore routing." };
            }
            status.Routed = routes != null;
            return status;
        }

        public Status Handle(Request request)
        {
            if (request == null || request.Version != 1) throw new InvalidDataException();
            var state = Inspect();
            if (request.Command == "status") return state;
            if (state.Active && request.Command != "connect" && state.Id != request.ExpectedId)
            {
                state.Error = "The active profile changed. Please try again.";
                return state;
            }
            if (request.Command == "disconnect")
            {
                Stop();
                state = Inspect();
                return state;
            }
            if (request.Command != "connect" && request.Command != "switch") throw new InvalidDataException();
            Guid id;
            if (!Guid.TryParseExact(request.Id, "N", out id) || request.Config == null) throw new InvalidDataException();
            var p = Profile.Parse(request.Config);
            RoutingPolicy policy = request.Direct == null ? null : new RoutingPolicy(p, request.Direct);
            if ((state.Active && request.Command != "switch") || !Tunnel.Installed) return state;
            if (Tunnel.ForeignTunnel())
            {
                state.Error = "Another WireGuard tunnel is active. Disconnect it first. No network settings were changed.";
                return state;
            }
            Stop();
            string stage = "start WireGuard";
            try
            {
                string config = p.Config;
                if (policy != null)
                {
                    stage = "enable IPv6 protection in Windows Firewall";
                    File.WriteAllText(Marker, "1");
                    Ipv6Guard.Install();
                    stage = "install the direct IPv4 routes on the current gateway";
                    routes = new DirectRoutes(policy);
                    if (!policy.Rules.DefaultDirect) routes.Stage();
                    stage = "reserve local DNS port 53 on loopback";
                    dns = new PolicyDns(policy, routes);
                    dns.Start();
                    config = policy.TunnelConfig(p);
                }
                stage = "start WireGuard";
                Tunnel.Start(config, id.ToString("N"));
                if (dns != null)
                {
                    stage = "install VPN country routes";
                    if (policy.Rules.DefaultDirect) routes.Stage();
                    stage = "verify the VPN path to the configured DNS servers";
                    if (!SpinWait.SpinUntil(routes.DnsThroughTunnel, 10000)) throw new IOException();
                    dns.Ready = true;
                }
                state = Inspect();
            }
            catch
            {
                Stop();
                state = new Status { Error = "Could not " + stage + ". Session changes were rolled back." };
            }
            return state;
        }
    }
}
