using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace WGSplit
{
    // Only the disposable WireGuard peer forwards packets to this loopback port.
    internal sealed class TunDnsServer : IDisposable
    {
        readonly UdpClient server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 29303));
        readonly Thread worker;
        public volatile bool Silent = false;
        public int Answers;

        public TunDnsServer()
        {
            worker = new Thread(Serve) { IsBackground = true };
            worker.Start();
        }

        void Serve()
        {
            var remote = new IPEndPoint(IPAddress.Any, 0);
            try
            {
                while (true)
                {
                    byte[] query = server.Receive(ref remote);
                    if (Silent || query.Length < 17 || query[5] != 1) continue;
                    int end = Array.IndexOf(query, (byte)0, 12);
                    if (end < 12 || end + 5 > query.Length) continue;
                    string name = Encoding.ASCII.GetString(query, 12, end - 12);
                    bool root = end == 12 && query[end + 2] == 2;
                    if (!root && (!name.EndsWith("\x04test", StringComparison.OrdinalIgnoreCase) || query[end + 2] != 1))
                        continue;
                    byte[] answer = root
                        ? new byte[] { 192,12, 0,2, 0,1, 0,0,0,0, 0,9, 2,110,115,4,116,101,115,116,0 }
                        : new byte[] { 192,12, 0,1, 0,1, 0,0,0,0, 0,4, 198,18,1,1 };
                    var reply = new byte[end + 5 + answer.Length];
                    Buffer.BlockCopy(query, 0, reply, 0, end + 5);
                    reply[2] = 0x81;
                    reply[3] = 0x80;
                    reply[7] = 1;
                    Array.Clear(reply, 8, 4);
                    Buffer.BlockCopy(answer, 0, reply, end + 5, answer.Length);
                    Interlocked.Increment(ref Answers);
                    server.Send(reply, reply.Length, remote);
                }
            }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
        }

        public void Dispose()
        {
            server.Close();
            worker.Join(2000);
        }
    }
}
