using System;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;

namespace WGSplit
{
    // One bounded check at startup. Never retain raw engine output or any peer configuration.
    internal sealed class TunDiagnostics
    {
        IPAddress local, resolver;
        string mode, dns;
        volatile string check = "skipped";
        volatile string warning;
        volatile bool cancelled;

        public void Configure(string address, bool throughVpn, bool hasDns, bool full, RoutingPolicy policy)
        {
            mode = policy == null ? (full ? "Full IPv4" : "Profile subnets") :
                (policy.Rules.DefaultDirect ? "Default Direct" : "Default VPN") +
                " with " + policy.Exceptions.Length + " exception prefixes";
            dns = !hasDns ? "System default" : throughVpn ? "WireGuard" : "Direct";
            if (!throughVpn) return;
            local = IPAddress.Parse(address);
            var bytes = local.GetAddressBytes();
            bytes[3]++;
            resolver = new IPAddress(bytes);
            check = "checking";
        }

        public void Observe(string message)
        {
            // Fixed categories only. Engine output can contain hostnames, keys and addresses.
            if (string.IsNullOrEmpty(message)) return;
            string line = message.ToLowerInvariant();
            if (line.Contains("access is denied") || line.Contains("permission denied")) warning = "Access denied.";
            else if (line.Contains("address already in use") || line.Contains("only one usage")) warning = "Port already in use.";
            else if (line.Contains("no route") || line.Contains("unreachable")) warning = "Network unreachable.";
            else if (line.Contains("decode config") || line.Contains("unknown field")) warning = "Engine rejected configuration.";
            else if (line.Contains("handshake")) warning = "WireGuard handshake error.";
            else if (line.Contains("wintun") || line.Contains("create tun")) warning = "TUN adapter error.";
            else if (line.Contains("dns:") || line.Contains("dns exchange")) warning = "DNS exchange failed.";
            else if (line.Contains("timeout") || line.Contains("deadline exceeded")) warning = "Network timeout.";
            else if (line.Contains("fatal")) warning = "Engine failed to start.";
        }

        public void Start()
        {
            if (resolver != null) ThreadPool.QueueUserWorkItem(Probe);
        }

        public void Stop() { cancelled = true; }

        internal static bool ValidReply(byte[] query, byte[] reply)
        {
            // A response for the matching root NS question with at least one answer.
            bool valid = reply.Length >= 29 && reply[0] == query[0] && reply[1] == query[1] &&
                (reply[2] & 0xfa) == 0x80 && (reply[3] & 15) == 0 && reply[4] == 0 && reply[5] == 1 &&
                (reply[6] != 0 || reply[7] != 0) && reply[12] == 0 && reply[13] == 0 &&
                reply[14] == 2 && reply[15] == 0 && reply[16] == 1;
            return valid;
        }

        void Probe(object unused)
        {
            try
            {
                // Use the TUN's DNS listener only. No fallback to a physical adapter or external test site.
                byte[] query = { 0,0, 1,0, 0,1, 0,0, 0,0, 0,0, 0, 0,2, 0,1 };
                byte[] id = new byte[2];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(id);
                query[0] = id[0];
                query[1] = id[1];
                for (int attempt = 0; attempt < 2 && !cancelled; attempt++)
                {
                    if (!DirectRoutes.UsesTunnel(resolver)) { check = "route"; return; }
                    using (var udp = new UdpClient(new IPEndPoint(local, 0)))
                    {
                        udp.Client.ReceiveTimeout = 3500;
                        udp.Connect(resolver, 53);
                        udp.Send(query, query.Length);
                        var remote = new IPEndPoint(IPAddress.Any, 0);
                        try
                        {
                            var reply = udp.Receive(ref remote);
                            check = ValidReply(query, reply) ? "verified" : "rejected";
                            return;
                        }
                        catch (SocketException e) { if (e.SocketErrorCode != SocketError.TimedOut) throw; }
                    }
                }
                check = "timeout";
            }
            catch (Exception) { check = "unavailable"; }
        }

        public void Apply(Status status)
        {
            status.DnsCheck = check;
            string result;
            switch (status.DnsCheck)
            {
                case "checking": result = "Checking VPN DNS…"; break;
                case "verified": result = "VPN DNS replied at startup."; break;
                case "route": result = "Windows did not route the DNS check to the TUN."; break;
                case "rejected": result = "The resolver returned no usable root NS answer."; break;
                case "timeout": result = "No VPN DNS reply. Check peer reachability and DNS."; break;
                case "unavailable": result = "Could not query the TUN DNS listener."; break;
                default: result = "No VPN DNS check for this profile."; break;
            }
            status.Diagnostics = mode + "\nDNS path: " + dns + "\n" + result;
            string detail = warning;
            if (detail != null) status.Diagnostics += "\nEngine: " + detail;
        }

        public string Warning { get { string result = warning; return result; } }
    }
}
