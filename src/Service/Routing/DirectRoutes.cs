using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;

namespace WGSplit
{
    // IPv4 subset of SOCKADDR_INET and MIB_IPFORWARD_ROW2 in the Windows x64 ABI.
    internal sealed class DirectRoutes : IDisposable
    {
        [StructLayout(LayoutKind.Explicit, Size = 28)]
        struct SocketAddress
        {
            [FieldOffset(0)] public ushort Family;
            [FieldOffset(4)] public uint Address;
        }
        [StructLayout(LayoutKind.Explicit, Size = 104)]
        struct Row
        {
            [FieldOffset(0)] public ulong Luid;
            [FieldOffset(8)] public uint Index;
            [FieldOffset(12)] public SocketAddress Destination;
            [FieldOffset(40)] public byte Length;
            [FieldOffset(44)] public SocketAddress Next;
            [FieldOffset(72)] public byte SiteLength;
            [FieldOffset(76)] public uint Valid;
            [FieldOffset(80)] public uint Preferred;
            [FieldOffset(84)] public uint Metric;
            [FieldOffset(88)] public uint Protocol;
            [FieldOffset(95)] public byte Immortal;
        }

        [DllImport("iphlpapi.dll")] static extern void InitializeIpForwardEntry(out Row row);
        [DllImport("iphlpapi.dll")] static extern uint GetIpForwardEntry2(ref Row row);
        [DllImport("iphlpapi.dll")] static extern uint CreateIpForwardEntry2(ref Row row);
        [DllImport("iphlpapi.dll")] static extern uint DeleteIpForwardEntry2(ref Row row);
        [DllImport("iphlpapi.dll")] static extern uint GetBestInterface(uint address, out uint index);
        [DllImport("iphlpapi.dll")] static extern uint GetBestRoute2(IntPtr luid, uint index, IntPtr source,
            ref SocketAddress dest, uint options, out Row row, out SocketAddress preferred);

        [DllImport("iphlpapi.dll")] static extern uint GetIpForwardTable2(ushort family, out IntPtr table);
        [DllImport("iphlpapi.dll")] static extern void FreeMibTable(IntPtr table);

        [StructLayout(LayoutKind.Sequential)]
        struct Table
        {
            public uint Count;
            public Row First;
        }

        [DllImport("iphlpapi.dll")] static extern uint ConvertInterfaceIndexToLuid(uint index, out ulong luid);

        const uint Metric = 347;
        static readonly string Journal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "direct-routes.bin");
        readonly Dictionary<uint, DateTime> hosts = new Dictionary<uint, DateTime>();
        readonly RoutingPolicy policy;
        readonly LocalNetworks lan;
        readonly Row gateway;
        ulong targetLuid;
        uint targetHop;
        readonly object changes = new object();
        Timer expiry;
        bool closed;

        static Row Make(ulong luid, uint next, uint address, byte length)
        {
            Row row;
            InitializeIpForwardEntry(out row);
            row.Luid = luid;
            row.Destination = new SocketAddress { Family = 2, Address = address };
            row.Next = new SocketAddress { Family = 2, Address = next };
            row.Length = row.SiteLength = length;
            row.Metric = Metric;
            row.Protocol = 3;
            return row;
        }

        // These routes disappear with the adapter. Keep their metric separate from the recovery journal.
        public static void AddTunnelRoute(ulong luid, string cidr)
        {
            var parts = cidr.Split('/');
            byte length = byte.Parse(parts[1]);
            var bytes = IPAddress.Parse(parts[0]).GetAddressBytes();
            for (int bit = length; bit < 32; bit++) bytes[bit / 8] &= (byte)~(128 >> (bit % 8));
            var row = Make(luid, 0, BitConverter.ToUInt32(bytes, 0), length);
            row.Metric = 0;
            uint result = CreateIpForwardEntry2(ref row);
            if (result != 0 && result != 5010) throw new System.ComponentModel.Win32Exception((int)result);
        }

        public DirectRoutes(RoutingPolicy policy, LocalNetworks lan)
        {
            this.policy = policy;
            this.lan = lan;
            // A LAN DNS server has no next hop. Look up a non-local address in the Windows
            // routing table to find the default gateway. No packets are sent.
            var probe = policy.Resolvers.Concat(new[] { IPAddress.Parse("1.1.1.1"), IPAddress.Parse("8.8.8.8") })
                .First(ip => !lan.Contains(ip));
            var dest = new SocketAddress { Family = 2, Address = BitConverter.ToUInt32(probe.GetAddressBytes(), 0) };
            uint index;
            SocketAddress source;
            if (GetBestInterface(dest.Address, out index) != 0 ||
                GetBestRoute2(IntPtr.Zero, index, IntPtr.Zero, ref dest, 0, out gateway, out source) != 0 ||
                gateway.Next.Address == 0 || gateway.Length != 0)
                throw new IOException("No direct default gateway.");
            if (!lan.HasInterface(index)) throw new IOException("A Wi-Fi, Ethernet or Bluetooth PAN gateway is required.");
        }

        // Resolve the WireGuard transport before installing the TUN routes.
        // Querying the local routing table does not send packets to the peer.
        internal static string PhysicalInterface(IPAddress endpoint, LocalNetworks lan)
        {
            uint index;
            if (GetBestInterface(BitConverter.ToUInt32(endpoint.GetAddressBytes(), 0), out index) != 0 ||
                !lan.HasInterface(index)) throw new IOException("No physical route to the peer.");
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up && n.Supports(NetworkInterfaceComponent.IPv4) &&
                n.GetIPProperties().GetIPv4Properties().Index == index);
            if (nic == null) throw new IOException("Interface disappeared.");
            string name = nic.Name;
            return name;
        }

        internal static bool UsesTunnel(IPAddress ip, string name = Tunnel.Name)
        {
            uint index;
            if (GetBestInterface(BitConverter.ToUInt32(ip.GetAddressBytes(), 0), out index) != 0)
                throw new IOException("Unable to resolve route.");
            bool matches = NetworkInterface.GetAllNetworkInterfaces().Any(n => n.Name == name
                && n.GetIPProperties().GetIPv4Properties().Index == index);
            return matches;
        }

        uint tunnelIndex;
        bool FindTunnel()
        {
            if (tunnelIndex == 0)
            {
                var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name == Tunnel.Name
                    && n.Supports(NetworkInterfaceComponent.IPv4));
                if (nic == null) return false;
                tunnelIndex = (uint)nic.GetIPProperties().GetIPv4Properties().Index;
            }
            return true;
        }

        public bool DnsPathsValid()
        {
            if (!FindTunnel()) return false;
            foreach (var ip in policy.Resolvers)
            {
                uint index;
                if (GetBestInterface(BitConverter.ToUInt32(ip.GetAddressBytes(), 0), out index) != 0
                    || (lan.Contains(ip) ? !lan.Contains(ip, index) : index != tunnelIndex)) return false;
            }
            return true;
        }

        public bool IsAvailable()
        {
            var row = gateway;
            bool available = GetIpForwardEntry2(ref row) == 0 && DnsPathsValid();
            return available;
        }

        public void Stage()
        {
            targetLuid = gateway.Luid;
            targetHop = gateway.Next.Address;
            var dnsAddresses = new HashSet<uint>(policy.Resolvers.Where(ip => !lan.Contains(ip)).Select(ip => BitConverter.ToUInt32(ip.GetAddressBytes(), 0)));
            if (policy.Rules.DefaultDirect)
            {
                if (!SpinWait.SpinUntil(FindTunnel, 10000) || ConvertInterfaceIndexToLuid(tunnelIndex, out targetLuid) != 0)
                    throw new IOException("Unable to find WireGuard interface.");
                targetHop = 0;
            }
            using (var file = new FileStream(Journal, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(file))
            {
                writer.Write(targetLuid);
                writer.Write(targetHop);
                if (policy.Rules.DefaultDirect)
                    foreach (uint address in dnsAddresses) Install(writer, address, 32);
                foreach (var prefix in policy.Exceptions)
                {
                    if (lan.Overrides(prefix.Network, prefix.Length)) continue;
                    uint addr = unchecked((uint)IPAddress.HostToNetworkOrder((int)prefix.Network));
                    if (prefix.Length == 32 && dnsAddresses.Contains(addr)) continue;
                    Install(writer, addr, prefix.Length);
                    if (file.Position % 320 < 5) writer.Flush();
                }
                writer.Flush();
                file.Flush(true);
            }
            expiry = new Timer(Expire, null, 1000, 1000);
        }

        void Install(BinaryWriter writer, uint address, byte length)
        {
            var row = Make(targetLuid, targetHop, address, length);
            uint error = CreateIpForwardEntry2(ref row);
            if (error == 5010) return;
            if (error != 0) throw new IOException("Could not stage an IPv4 route.");
            writer.Write(address);
            writer.Write(length);
        }

        static bool Remove(Row row)
        {
            uint result = GetIpForwardEntry2(ref row);
            if (result == 1168 || result == 2) return true;
            if (result != 0) return false;
            if (row.Metric != Metric || row.Protocol != 3) return true;
            result = DeleteIpForwardEntry2(ref row);
            bool removed = result == 0 || result == 1168;
            return removed;
        }

        // Match a single Windows table snapshot against the session journal. Looking up
        // every prefix separately makes large country policies slow to disconnect.
        static List<Row> Snapshot(ulong luid, uint next)
        {
            IntPtr table;
            if (GetIpForwardTable2(2, out table) != 0) throw new IOException("Unable to read route table.");
            var rows = new List<Row>();
            try
            {
                int count = Marshal.ReadInt32(table);
                int stride = Marshal.SizeOf(typeof(Row));
                int offset = Marshal.OffsetOf(typeof(Table), "First").ToInt32();
                for (int i = 0; i < count; i++)
                {
                    var address = IntPtr.Add(table, offset + i * stride);
                    var row = (Row)Marshal.PtrToStructure(address, typeof(Row));
                    if (row.Luid == luid && row.Next.Address == next && row.Metric == Metric && row.Protocol == 3)
                        rows.Add(row);
                }
            }
            finally { FreeMibTable(table); }
            return rows;
        }

        public static void Recover()
        {
            if (!File.Exists(Journal)) return;
            bool failed = false;
            using (var reader = new BinaryReader(File.OpenRead(Journal)))
            {
                if (reader.BaseStream.Length >= 12)
                {
                    ulong luid = reader.ReadUInt64();
                    uint next = reader.ReadUInt32();
                    var owned = new HashSet<ulong>();
                    while (reader.BaseStream.Position + 5 <= reader.BaseStream.Length)
                        owned.Add(((ulong)reader.ReadUInt32() << 8) | reader.ReadByte());
                    foreach (Row entry in Snapshot(luid, next))
                    {
                        if (!owned.Contains(((ulong)entry.Destination.Address << 8) | entry.Length)) continue;
                        var row = entry;
                        uint result = DeleteIpForwardEntry2(ref row);
                        if (result != 0 && result != 1168) failed = true;
                    }
                }
            }
            if (failed) throw new IOException("Route cleanup incomplete.");
            File.Delete(Journal);
        }

        public void BeforeAnswer(IPAddress ip, int seconds, bool direct)
        {
            if (lan.Contains(ip) || policy.HasExplicitRoute(ip) || !RoutingPolicy.Public(ip) || policy.Resolvers.Contains(ip)) return;
            uint address = BitConverter.ToUInt32(ip.GetAddressBytes(), 0);
            lock (changes)
            {
                if (closed) throw new IOException();
                if (direct == policy.Rules.DefaultDirect)
                {
                    if (hosts.ContainsKey(address)) Drop(address);
                    return;
                }
                if (!hosts.ContainsKey(address))
                {
                    if (hosts.Count >= 2048) throw new IOException();
                    var row = Make(targetLuid, targetHop, address, 32);
                    row.Valid = row.Preferred = 3600;
                    row.Immortal = 0;
                    if (CreateIpForwardEntry2(ref row) != 0) throw new IOException();
                }
                hosts[address] = DateTime.UtcNow.AddSeconds(Math.Min(3600, Math.Max(1, seconds)));
            }
        }

        void Drop(uint ip)
        {
            if (Remove(Make(targetLuid, targetHop, ip, 32))) hosts.Remove(ip);
        }

        void Expire(object unused)
        {
            lock (changes)
            {
                if (closed) return;
                foreach (var ip in hosts.Where(h => h.Value <= DateTime.UtcNow).Select(h => h.Key).ToArray())
                    Drop(ip);
            }
        }

        public void Dispose()
        {
            lock (changes)
            {
                closed = true;
                if (expiry != null) expiry.Dispose();
                foreach (uint ip in hosts.Keys.ToArray()) Drop(ip);
                Recover();
            }
        }
    }
}
