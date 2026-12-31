using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace WGSplit
{
    // A loopback-only forwarder. Never emit an A answer before its path has been selected.
    internal sealed class PolicyDns : IDisposable
    {
        readonly RoutingPolicy policy;
        readonly DirectRoutes routes;
        readonly SemaphoreSlim capacity = new SemaphoreSlim(48);
        readonly UdpClient udp = new UdpClient(AddressFamily.InterNetwork);
        readonly TcpListener tcp = new TcpListener(IPAddress.Loopback, 53);
        volatile bool closed;
        public volatile bool Ready;

        public PolicyDns(RoutingPolicy policy, DirectRoutes routes)
        {
            this.policy = policy;
            this.routes = routes;
        }

        public void Start()
        {
            udp.ExclusiveAddressUse = true;
            udp.Client.Bind(new IPEndPoint(IPAddress.Loopback, 53));
            tcp.ExclusiveAddressUse = true;
            tcp.Start(48);
            new Thread(ReceiveUdp) { IsBackground = true }.Start();
            new Thread(ReceiveTcp) { IsBackground = true }.Start();
        }

        static int U16(byte[] data, int pos)
        {
            if (pos + 2 > data.Length) throw new InvalidDataException();
            int number = data[pos] * 256 + data[pos + 1];
            return number;
        }

        static string ReadName(byte[] data, ref int pos)
        {
            int cursor = pos, resume = -1;
            var text = new StringBuilder();
            for (int step = 0; step < 128 && cursor < data.Length; step++)
            {
                int length = data[cursor++];
                if (length == 0)
                {
                    pos = resume < 0 ? cursor : resume;
                    string name = text.ToString();
                    return name;
                }
                if ((length & 192) == 192)
                {
                    if (resume < 0) resume = cursor + 1;
                    int pointer = U16(data, cursor - 1) & 16383;
                    if (pointer >= cursor - 1) throw new InvalidDataException();
                    cursor = pointer;
                    continue;
                }
                if (length > 63 || cursor + length > data.Length || text.Length + length > 254)
                    throw new InvalidDataException();
                if (text.Length > 0) text.Append('.');
                for (int j = 0; j < length; j++)
                {
                    byte value = data[cursor++];
                    if (value == '.' || value < 33 || value > 126) throw new InvalidDataException();
                    text.Append((char)value);
                }
            }
            throw new InvalidDataException();
        }

        internal static void Classify(byte[] query, byte[] reply, Func<string, bool> direct, Action<IPAddress, int, bool> apply)
        {
            if (query.Length < 17 || reply.Length < 17 || U16(query, 0) != U16(reply, 0) ||
                U16(query, 4) != 1 || U16(reply, 4) != 1 || (reply[2] & 128) == 0) throw new InvalidDataException();
            int q = 12, r = 12;
            string host = ReadName(query, ref q);
            if (!host.Equals(ReadName(reply, ref r), StringComparison.OrdinalIgnoreCase) ||
                U16(query, q) != U16(reply, r) || U16(query, q + 2) != U16(reply, r + 2)) throw new InvalidDataException();
            if ((reply[2] & 2) != 0 || (reply[3] & 15) != 0 || U16(query, q + 2) != 1) return;
            r += 4;
            int answers = U16(reply, 6);
            if (answers > 256) throw new InvalidDataException();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { host };
            var addresses = new List<IPAddress>();
            int ttl = 3600;
            for (int i = 0; i < answers; i++)
            {
                string name = ReadName(reply, ref r);
                int type = U16(reply, r), cls = U16(reply, r + 2);
                int seconds = U16(reply, r + 4) == 0 ? U16(reply, r + 6) : 3600;
                int size = U16(reply, r + 8);
                r += 10;
                if (r + size > reply.Length) throw new InvalidDataException();
                if (cls == 1 && names.Contains(name))
                {
                    if (type == 5)
                    {
                        int alias = r;
                        names.Add(ReadName(reply, ref alias));
                        if (alias != r + size) throw new InvalidDataException();
                        ttl = Math.Min(ttl, seconds);
                    }
                    if (type == 1 && size == 4)
                    {
                        addresses.Add(new IPAddress(new byte[] {reply[r], reply[r+1], reply[r+2], reply[r+3]}));
                        ttl = Math.Min(ttl, seconds);
                    }
                }
                r += size;
            }
            foreach (var ip in addresses) apply(ip, ttl, direct(host));
        }

        static byte[] Read(NetworkStream stream)
        {
            int high = stream.ReadByte(), low = stream.ReadByte();
            if (high < 0 || low < 0 || high >= 64) throw new InvalidDataException();
            int size = high * 256 + low;
            var bytes = new byte[size];
            for (int i = 0; i < size;)
            {
                int count = stream.Read(bytes, i, size - i);
                if (count == 0) throw new IOException();
                i += count;
            }
            return bytes;
        }

        static void Send(NetworkStream stream, byte[] data)
        {
            stream.WriteByte((byte)(data.Length >> 8));
            stream.WriteByte((byte)data.Length);
            stream.Write(data, 0, data.Length);
        }

        static byte[] Forward(byte[] request, IPAddress server, bool useTcp)
        {
            byte[] result;
            if (useTcp)
            {
                using (var socket = new TcpClient())
                {
                    socket.SendTimeout = socket.ReceiveTimeout = 2400;
                    if (!socket.ConnectAsync(server, 53).Wait(2000)) throw new IOException();
                    var stream = socket.GetStream();
                    Send(stream, request);
                    result = Read(stream);
                }
            }
            else
            {
                using (var socket = new UdpClient())
                {
                    socket.Client.ReceiveTimeout = 1800;
                    socket.Connect(server, 53);
                    socket.Send(request, request.Length);
                    IPEndPoint remote = null;
                    result = socket.Receive(ref remote);
                }
            }
            return result;
        }

        byte[] Resolve(byte[] data, bool useTcp)
        {
            if (data.Length < 17 || data.Length > 4096 || (data[2] & 248) != 0 || U16(data, 4) != 1)
                throw new InvalidDataException();
            if (!Ready || closed) throw new IOException();
            foreach (var server in policy.Resolvers)
            {
                if (closed || !routes.DnsThroughTunnel()) break;
                try
                {
                    var reply = Forward(data, server, useTcp);
                    Classify(data, reply, policy.Rules.HostIsDirect, routes.BeforeAnswer);
                    return reply;
                }
                catch (Exception) { if (closed || !routes.DnsThroughTunnel()) break; }
            }
            throw new IOException();
        }

        void ReceiveUdp()
        {
            while (!closed)
            {
                try
                {
                    IPEndPoint client = null;
                    byte[] data = udp.Receive(ref client);
                    if (!IPAddress.IsLoopback(client.Address) || !capacity.Wait(0)) continue;
                    ThreadPool.QueueUserWorkItem(delegate {
                        try
                        {
                            var reply = Resolve(data, false);
                            udp.Send(reply, reply.Length, client);
                        }
                        catch { /* Drop failed queries without logging names. */ }
                        finally { capacity.Release(); }
                    });
                }
                catch { if (!closed) Thread.Sleep(100); }
            }
        }

        void ReceiveTcp()
        {
            while (!closed)
            {
                try
                {
                    var client = tcp.AcceptTcpClient();
                    if (!IPAddress.IsLoopback(((IPEndPoint)client.Client.RemoteEndPoint).Address) || !capacity.Wait(0))
                    { client.Close(); continue; }
                    ThreadPool.QueueUserWorkItem(delegate {
                        try
                        {
                            client.ReceiveTimeout = client.SendTimeout = 3000;
                            var stream = client.GetStream();
                            Send(stream, Resolve(Read(stream), true));
                        }
                        catch { /* Close bounded local requests on failure. */ }
                        finally { client.Close(); capacity.Release(); }
                    });
                }
                catch { if (!closed) Thread.Sleep(100); }
            }
        }

        public void Dispose()
        {
            closed = true;
            Ready = false;
            udp.Close();
            tcp.Stop();
        }
    }
}
