using System;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]

namespace WGSplit
{
    // WireGuardNT 1.1 wireguard.h. Each structure is aligned to eight bytes.
    internal sealed class WireGuardAdapter : SafeHandleZeroOrMinusOneIsInvalid
    {
        const int Header = 80, Peer = 136, AllowedIp = 24;
        const int PrivateKey = 2, ListenPort = 4, ReplacePeers = 8;
        const int PublicKey = 1, PresharedKey = 2, Keepalive = 4, Endpoint = 8, ReplaceAllowed = 32;
        const string Library = "wireguard.dll";
        int capacity;
        public readonly ulong Luid;

        [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        static extern IntPtr WireGuardCreateAdapter(string name, string type, IntPtr guid);
        [DllImport(Library)] static extern void WireGuardCloseAdapter(IntPtr adapter);
        [DllImport(Library)] static extern void WireGuardGetAdapterLUID(WireGuardAdapter adapter, out ulong luid);
        [DllImport(Library, SetLastError = true)]
        static extern bool WireGuardSetAdapterState(WireGuardAdapter adapter, int state);
        [DllImport(Library, SetLastError = true)]
        static extern bool WireGuardGetAdapterState(WireGuardAdapter adapter, out int state);
        [DllImport(Library, SetLastError = true)]
        static extern bool WireGuardSetConfiguration(WireGuardAdapter adapter, byte[] config, int size);
        [DllImport(Library, SetLastError = true)]
        static extern bool WireGuardGetConfiguration(WireGuardAdapter adapter, [Out] byte[] config, ref int size);

        public WireGuardAdapter(string name) : base(true)
        {
            SetHandle(WireGuardCreateAdapter(name, "WG Split", IntPtr.Zero));
            if (IsInvalid) throw new Win32Exception();
            WireGuardGetAdapterLUID(this, out Luid);
        }

        protected override bool ReleaseHandle()
        {
            WireGuardCloseAdapter(handle);
            return true;
        }

        public void Enable()
        {
            if (!WireGuardSetAdapterState(this, 1)) throw new Win32Exception();
        }

        static void WriteKey(byte[] buffer, int offset, string key)
        {
            var bytes = Convert.FromBase64String(key);
            try { Buffer.BlockCopy(bytes, 0, buffer, offset, 32); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        public static byte[] Encode(Profile profile, IPAddress address)
        {
            var routes = profile.Routes.Split(',');
            var data = new byte[Header + Peer + routes.Length * AllowedIp];
            try
            {
                data[0] = PrivateKey | ReplacePeers;
                data[72] = 1;
                data[Header] = PublicKey | Endpoint | ReplaceAllowed;
                foreach (var line in profile.Config.Split('\n'))
                {
                    int split = line.IndexOf('=');
                    if (split < 0) continue;
                    string value = line.Substring(split + 1).Trim();
                    switch (line.Substring(0, split).Trim())
                    {
                        case "PrivateKey": WriteKey(data, 6, value); break;
                        case "PublicKey": WriteKey(data, Header + 8, value); break;
                        case "PresharedKey":
                            data[Header] |= PresharedKey;
                            WriteKey(data, Header + 40, value);
                            break;
                        case "ListenPort":
                            data[0] |= ListenPort;
                            BitConverter.GetBytes(ushort.Parse(value)).CopyTo(data, 4);
                            break;
                        case "PersistentKeepalive":
                            data[Header] |= Keepalive;
                            BitConverter.GetBytes(ushort.Parse(value)).CopyTo(data, Header + 72);
                            break;
                    }
                }
                data[Header + 76] = 2;
                ushort port = ushort.Parse(profile.Endpoint.Split(':')[1]);
                data[Header + 78] = (byte)(port >> 8);
                data[Header + 79] = (byte)port;
                address.GetAddressBytes().CopyTo(data, Header + 80);
                BitConverter.GetBytes(routes.Length).CopyTo(data, Header + 128);
                for (int i = 0; i < routes.Length; i++)
                {
                    int offset = Header + Peer + i * AllowedIp;
                    var prefix = routes[i].Trim().Split('/');
                    byte length = byte.Parse(prefix[1]);
                    var ip = IPAddress.Parse(prefix[0]).GetAddressBytes();
                    for (int j = length; j < 32; j++) ip[j / 8] &= (byte)~(128 >> (j % 8));
                    ip.CopyTo(data, offset);
                    data[offset + 16] = 2;
                    data[offset + 18] = length;
                }
                return data;
            }
            catch { Array.Clear(data, 0, data.Length); throw; }
        }

        public void Configure(Profile profile, IPAddress endpoint)
        {
            byte[] data = Encode(profile, endpoint);
            try
            {
                if (!WireGuardSetConfiguration(this, data, data.Length)) throw new Win32Exception();
                capacity = data.Length;
            }
            finally { Array.Clear(data, 0, data.Length); }
        }

        public long Inspect(out string publicKey, Status status = null)
        {
            int state;
            if (!WireGuardGetAdapterState(this, out state) || state != 1) throw new IOException();
            int size = capacity;
            var data = new byte[size];
            try
            {
                if (!WireGuardGetConfiguration(this, data, ref size)) throw new Win32Exception();
                if (size < Header + Peer || BitConverter.ToInt32(data, 72) != 1) throw new IOException();
                publicKey = null;
                if (status == null) publicKey = Convert.ToBase64String(data, 38, 32);
                else
                {
                    status.Sent = BitConverter.ToInt64(data, Header + 104);
                    status.Received = BitConverter.ToInt64(data, Header + 112);
                }
                long fileTime = BitConverter.ToInt64(data, Header + 120);
                long seconds = fileTime == 0 ? 0 : DateTimeOffset.FromFileTime(fileTime).ToUnixTimeSeconds();
                return seconds;
            }
            finally { Array.Clear(data, 0, data.Length); }
        }
    }
}
