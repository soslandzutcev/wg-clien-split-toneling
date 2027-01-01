using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace WGSplit
{
    // Match on-link networks only. A remote RFC 1918 network can still be a VPN destination.
    internal sealed class LocalNetworks
    {
        // Windows x64 MIB_IF_ROW2. The physical medium distinguishes Bluetooth PAN
        // from the generic Ethernet interface type exposed by many PAN drivers.
        [StructLayout(LayoutKind.Explicit, Size = 1352)]
        struct InterfaceRow
        {
            [FieldOffset(8)] public uint Index;
            [FieldOffset(1140)] public uint PhysicalMedium;
            [FieldOffset(1152)] public byte Flags;
        }

        [DllImport("iphlpapi.dll")] static extern uint GetIfEntry2(ref InterfaceRow row);

        struct Subnet
        {
            public uint Index, Network, Mask;
            public byte Length;
        }
        readonly List<Subnet> networks = new List<Subnet>();

        public string[] Prefixes()
        {
            var prefixes = networks.Select(n =>
                new IPAddress(BitConverter.GetBytes(IPAddress.HostToNetworkOrder((int)n.Network))) + "/" + n.Length)
                .Distinct().ToArray();
            return prefixes;
        }

        internal static bool Eligible(NetworkInterfaceType type, uint medium, bool hardware, bool gateway)
        {
            const uint wireless = 1, nativeWifi = 9, bluetooth = 10, ethernet = 14;
            bool wired = type == NetworkInterfaceType.Ethernet || type == NetworkInterfaceType.GigabitEthernet ||
                type == NetworkInterfaceType.FastEthernetFx || type == NetworkInterfaceType.FastEthernetT;
            bool supported = medium == bluetooth || type == NetworkInterfaceType.Wireless80211 ||
                medium == nativeWifi || medium == wireless || (wired && (hardware || gateway || medium == ethernet));
            return supported;
        }

        public static LocalNetworks Capture()
        {
            var result = new LocalNetworks();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || !nic.Supports(NetworkInterfaceComponent.IPv4)
                    || nic.Name == Tunnel.Name) continue;
                var props = nic.GetIPProperties();
                var row = new InterfaceRow { Index = (uint)props.GetIPv4Properties().Index };
                bool known = GetIfEntry2(ref row) == 0;
                bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !g.Address.Equals(IPAddress.Any));
                if (!Eligible(nic.NetworkInterfaceType, row.PhysicalMedium, known && (row.Flags & 1) != 0, gateway))
                    continue;
                foreach (var address in props.UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetwork || address.IPv4Mask == null ||
                        address.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Preferred) continue;
                    result.Add(row.Index, address.Address, address.IPv4Mask);
                }
            }
            return result;
        }

        static uint Number(IPAddress address)
        {
            uint value = unchecked((uint)IPAddress.NetworkToHostOrder(BitConverter.ToInt32(address.GetAddressBytes(), 0)));
            return value;
        }

        internal void Add(uint index, IPAddress address, IPAddress mask)
        {
            uint bits = Number(mask);
            if (bits == 0) return;
            byte length = 0;
            for (uint remaining = bits; remaining != 0; remaining <<= 1) length++;
            networks.Add(new Subnet { Index = index, Network = Number(address) & bits, Mask = bits, Length = length });
        }

        public bool HasInterface(uint index)
        {
            bool found = networks.Any(n => n.Index == index);
            return found;
        }

        public bool Contains(IPAddress address, uint index = 0)
        {
            uint value = Number(address);
            foreach (var subnet in networks)
                if ((index == 0 || subnet.Index == index) && (value & subnet.Mask) == subnet.Network) return true;
            return false;
        }

        // A broader route is safe: Windows gives the more specific on-link prefix priority.
        public bool Overrides(uint network, byte length)
        {
            foreach (var subnet in networks)
                if (length >= subnet.Length && (network & subnet.Mask) == subnet.Network) return true;
            return false;
        }

        public bool Overrides(string cidr)
        {
            var parts = cidr.Split('/');
            bool conflict = Overrides(Number(IPAddress.Parse(parts[0])), byte.Parse(parts[1]));
            return conflict;
        }
    }
}
