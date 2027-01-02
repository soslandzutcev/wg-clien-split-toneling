using System;
using System.IO;

namespace WGSplit
{
    internal sealed partial class TrafficController
    {
        static readonly string Marker = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "routing.active");

        string lastFailure;

        public void Recover()
        {
            if (File.Exists(Marker)) Stop();
        }

        public void Stop()
        {
            EndSession();
            Tunnel.Stop();
            if (File.Exists(Marker))
            {
                DirectRoutes.Recover();
                Ipv6Guard.Remove();
                File.Delete(Marker);
            }
        }

        Status Inspect(string selected = null)
        {
            var status = Tunnel.Inspect();
            if (status.Routed && status.State == "failed")
            {
                lastFailure = "The TUN process exited. Reconnect to retry.\n" + status.Diagnostics;
                Stop();
                status = new Status { Error = "The TUN process exited. Reconnect to retry." };
            }
            if (!status.Active) status.Diagnostics = lastFailure;
            AttachUsage(status, selected);
            return status;
        }

        public Status Handle(Request request)
        {
            if (request == null || request.Version != 1) throw new InvalidDataException();
            var state = Inspect(request.Id);
            if (request.Command == "forget")
            {
                Guid removed;
                if (!Guid.TryParseExact(request.Id, "N", out removed)) throw new InvalidDataException();
                string key = removed.ToString("N");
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
                Stop();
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
                state.Error = "Another WireGuard tunnel is active. Disconnect it first. No network settings were changed.";
                return state;
            }
            Stop();
            lastFailure = null;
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
                stage = "start WireGuard";
                Tunnel.Start(p, policy, lan, id.ToString("N"), ref stage);
                BeginSession();
                state = Inspect();
            }
            catch
            {
                Stop();
                lastFailure = "Could not " + stage + ". Session changes were rolled back.";
                state = new Status { Error = lastFailure, Diagnostics = lastFailure };
            }
            return state;
        }
    }
}
