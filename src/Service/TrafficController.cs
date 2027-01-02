using System;
using System.IO;
using System.Threading;

namespace WGSplit
{
    internal sealed partial class TrafficController
    {
        static readonly string Marker = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "routing.active");
        DirectRoutes routes;
        DirectRoutes retained;
        Timer gatewayWatch;
        PolicyDns dns;

        public void Recover()
        {
            Stop();
        }

        void CheckGateway(object sender)
        {
            lock (SyncRoot)
            {
                if (retained == null || retained != sender) return;
                try
                {
                    if (!retained.GatewayStillCurrent()) Stop();
                }
                catch (IOException) { /* Retry cleanup on the next check. */ }
            }
        }

        void EndWatch()
        {
            if (gatewayWatch != null) gatewayWatch.Dispose();
            gatewayWatch = null;
            retained = null;
        }

        public void Stop(bool keep = false)
        {
            if (dns != null) { dns.Dispose(); dns = null; }
            EndSession();
            Tunnel.Stop();
            if (routes != null)
            {
                if (routes.Close(keep)) retained = routes;
                routes = null;
            }
            if (!keep || retained == null || !retained.GatewayStillCurrent())
            {
                DirectRoutes.Recover();
                EndWatch();
            }
            else if (gatewayWatch == null)
                gatewayWatch = new Timer(CheckGateway, retained, 5000, 5000);
            if (File.Exists(Marker))
            {
                Ipv6Guard.Remove();
                File.Delete(Marker);
            }
        }

        Status Inspect(string selected = null)
        {
            var status = Tunnel.Inspect();
            if (routes != null && (!status.Active || status.State == "failed" || !routes.IsAvailable()))
            {
                Stop();
                status = new Status { Error = "The tunnel or direct gateway changed. Reconnect to restore routing." };
            }
            AttachUsage(status, selected);
            status.Routed = routes != null;
            status.Retained = retained != null;
            status.ReusedRoutes = routes == null ? 0 : routes.Reused;
            return status;
        }

        public Status Handle(Request request)
        {
            if (request == null || request.Version != 1) throw new InvalidDataException();
            var state = Inspect(request.Id);
            if (request.Command == "clear-routes")
            {
                if (!state.Active) Stop();
                state = Inspect(request.Id);
                return state;
            }
            if (request.Command == "forget")
            {
                Guid removed;
                if (!Guid.TryParseExact(request.Id, "N", out removed)) throw new InvalidDataException();
                string key = removed.ToString("N");
                if (retained != null) { Stop(); state = Inspect(); }
                if (state.Active && state.Id == key)
                {
                    if (request.ExpectedId != key)
                    {
                        state.Error = "This profile is now connected. Confirm disconnection before removing it.";
                        return state;
                    }
                    Stop();
                    state = Inspect();
                }
                TrafficMeter.Remove(key);
                if (key == cachedId) { meter = null; cachedId = null; }
                if (!state.Active) state.Usage = null;
                return state;
            }
            if (request.Command == "status") return state;
            if (state.Active && request.Command != "connect" && state.Id != request.ExpectedId)
            {
                state.Error = "The active profile changed. Please try again.";
                return state;
            }
            if (request.Command == "disconnect")
            {
                Stop(request.KeepDirectRoutes);
                state = Inspect(request.ExpectedId);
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
                if (retained != null) { Stop(); state = Inspect(); }
                state.Error = "Another WireGuard tunnel is active. Disconnect it first.";
                return state;
            }
            Stop(request.KeepDirectRoutes && policy != null && !policy.Rules.DefaultDirect);
            bool reuse = retained != null;
            EndWatch();
            string stage = "start WireGuard";
            try
            {
                stage = "identify local IPv4 networks";
                var lan = LocalNetworks.Capture();
                if (p.Full)
                {
                    stage = "enable IPv6 protection in Windows Firewall";
                    File.WriteAllText(Marker, "1");
                    Ipv6Guard.Install();
                }
                if (policy != null)
                {
                    stage = "install the direct IPv4 routes on the current gateway";
                    routes = new DirectRoutes(policy, lan, reuse);
                    if (!policy.Rules.DefaultDirect) routes.Stage(reuse);
                    stage = "reserve local DNS port 53 on loopback";
                    dns = new PolicyDns(policy, routes);
                    dns.Start();
                }
                stage = "start WireGuard";
                Tunnel.Start(p, policy, lan, id.ToString("N"), ref stage);
                BeginSession();
                if (dns != null)
                {
                    stage = "install VPN country routes";
                    if (policy.Rules.DefaultDirect) routes.Stage();
                    stage = "verify the routes to the configured DNS servers";
                    if (!SpinWait.SpinUntil(routes.DnsPathsValid, 10000)) throw new IOException();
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
