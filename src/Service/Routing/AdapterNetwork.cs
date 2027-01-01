using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;

namespace WGSplit
{
    internal static class AdapterNetwork
    {
        // MIB_UNICASTIPADDRESS_ROW (Windows x64).
        [StructLayout(LayoutKind.Explicit, Size = 80)]
        struct AddressRow
        {
            [FieldOffset(0)] public ushort Family;
            [FieldOffset(4)] public uint Address;
            [FieldOffset(32)] public ulong Luid;
            [FieldOffset(60)] public byte Prefix;
            [FieldOffset(64)] public int DadState;
        }

        [DllImport("iphlpapi.dll")] static extern void InitializeUnicastIpAddressEntry(out AddressRow row);
        [DllImport("iphlpapi.dll")] static extern uint CreateUnicastIpAddressEntry(ref AddressRow row);
        [DllImport("iphlpapi.dll")] static extern uint ConvertInterfaceLuidToIndex(ref ulong luid, out uint index);

        // Only numeric interface IDs, validated integers and canonical IPv4 literals are passed to netsh.
        static void Configure(string command)
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"),
                "interface ipv4 " + command) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
            };
            using (var process = Process.Start(start))
            {
                if (!process.WaitForExit(8000)) { process.Kill(); throw new TimeoutException(); }
                if (process.ExitCode != 0) throw new IOException();
            }
        }

        public static void Prepare(ulong luid, Profile profile, RoutingPolicy policy, LocalNetworks lan, ref string stage)
        {
            uint index = 0;
            if (!SpinWait.SpinUntil(() => ConvertInterfaceLuidToIndex(ref luid, out index) == 0, 5000))
                throw new IOException();
            foreach (string value in profile.Addresses.Split(',').Distinct())
            {
                var parts = value.Trim().Split('/');
                AddressRow row;
                InitializeUnicastIpAddressEntry(out row);
                row.Family = 2;
                row.Address = BitConverter.ToUInt32(IPAddress.Parse(parts[0]).GetAddressBytes(), 0);
                // Do not let the adapter create an automatic on-link route over a physical LAN.
                row.Prefix = lan.Overrides(value.Trim()) ? (byte)32 : byte.Parse(parts[1]);
                row.Luid = luid;
                row.DadState = 4;
                uint result = CreateUnicastIpAddressEntry(ref row);
                if (result != 0) throw new Win32Exception((int)result);
            }
            stage = "set the tunnel MTU";
            int mtu = 1420;
            foreach (var line in profile.Config.Split('\n'))
                if (line.StartsWith("MTU = ", StringComparison.Ordinal)) mtu = int.Parse(line.Substring(6));
            Configure("set interface interface=" + index + " metric=1 mtu=" + mtu + " store=active");

            stage = "set the adapter DNS servers";
            string dns = policy == null ? profile.Dns : RoutingPolicy.Stub;
            if (dns != "System default")
            {
                int position = 0;
                foreach (var server in dns.Split(',').Select(s => IPAddress.Parse(s.Trim())).Distinct())
                {
                    position++;
                    if (position == 1)
                        Configure("set dnsservers name=" + index + " source=static address=" + server + " register=none validate=no");
                    else Configure("add dnsservers name=" + index + " address=" + server + " index=" + position + " validate=no");
                }
            }
            stage = "install the tunnel routes";
            foreach (string cidr in TunnelRoutes(profile, policy, lan)) DirectRoutes.AddTunnelRoute(luid, cidr);
        }

        public static string[] TunnelRoutes(Profile profile, RoutingPolicy policy, LocalNetworks lan)
        {
            if (policy != null && policy.Rules.DefaultDirect) return new string[0];
            var routes = profile.Routes.Split(',').Select(s => s.Trim())
                .SelectMany(s => s == "0.0.0.0/0" ? new[] { "0.0.0.0/1", "128.0.0.0/1" } : new[] { s });
            if (policy != null) routes = routes.Concat(policy.Resolvers.Select(ip => ip + "/32"));
            var result = routes.Distinct().Where(cidr => !lan.Overrides(cidr)).ToArray();
            return result;
        }
    }
}
