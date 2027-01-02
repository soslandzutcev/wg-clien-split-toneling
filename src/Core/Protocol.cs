using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WGSplit
{
    public sealed class Request
    {
        public int Version = 1;
        public string Command, ExpectedId;
        public string Id;
        public string Config, Direct;
        public bool KeepDirectRoutes;
    }

    public sealed class Status
    {
        public string State = "off", Id = "", Error = "";
        public long Handshake, Received, Sent;
        public Traffic Usage;
        public bool Routed;
        public bool Retained;
        public int ReusedRoutes;
        public bool Connected
        {
            get
            {
                long age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Handshake;
                bool connected = State == "on" && Handshake > 0 && age >= 0 && age < 180;
                return connected;
            }
        }
        public bool Active { get { bool active = State == "on" || State == "pending" || State == "failed"; return active; } }
    }

    internal static class Protocol
    {
        public const string Service = "WGSplitBroker", Pipe = "WGSplit.Broker.v1";
        const int MaxFrame = 1024 * 1024;

        public static void Write<T>(Stream stream, T value)
        {
            using (var buffer = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(buffer, value);
                int size = checked((int)buffer.Length);
                byte[] data = buffer.GetBuffer();
                try
                {
                    if (size > MaxFrame) throw new InvalidDataException();
                    stream.Write(BitConverter.GetBytes(size), 0, 4);
                    stream.Write(data, 0, size);
                }
                finally { Array.Clear(data, 0, size); }
            }
        }

        static void Fill(Stream stream, byte[] data, int timeout)
        {
            int offset = 0;
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeout);
            while (offset < data.Length)
            {
                var read = stream.ReadAsync(data, offset, data.Length - offset);
                int wait = Math.Max(0, (int)(end - DateTime.UtcNow).TotalMilliseconds);
                if (!read.Wait(wait) || read.Result == 0) throw new IOException();
                offset += read.Result;
            }
        }

        public static T Read<T>(Stream stream, int timeout)
        {
            var header = new byte[4];
            Fill(stream, header, timeout);
            int size = BitConverter.ToInt32(header, 0);
            if (size <= 0 || size > MaxFrame) throw new InvalidDataException();
            byte[] data = new byte[size];
            try
            {
                Fill(stream, data, timeout);
                using (var buffer = new MemoryStream(data))
                {
                    var value = (T)new DataContractJsonSerializer(typeof(T)).ReadObject(buffer);
                    return value;
                }
            }
            finally { Array.Clear(data, 0, size); }
        }

        [DllImport("kernel32.dll")]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
        [DllImport("advapi32.dll")]
        static extern bool QueryServiceStatusEx(SafeHandle service, int level, [Out] uint[] info, int bytes, out int required);

        public static Status Send(Request request)
        {
            using (var client = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut, PipeOptions.Asynchronous,
                TokenImpersonationLevel.Identification))
            {
                client.Connect(1500);
                uint pid;
                var info = new uint[9];
                int required;
                // Query-only access. Never send keys to a pipe created by another process.
                using (var scm = OpenSCManager(null, null, 1))
                using (var service = OpenService(scm, Service, 4))
                {
                    if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out pid) || pid == 0 ||
                        !QueryServiceStatusEx(service, 0, info, 36, out required) || info[7] != pid || info[1] != 4)
                        throw new UnauthorizedAccessException();
                }
                Write(client, request);
                Status status = Read<Status>(client, 180000);
                client.WriteByte(1);
                return status;
            }
        }

        sealed class ServiceHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public ServiceHandle() : base(true) {}
            protected override bool ReleaseHandle() { bool closed = CloseServiceHandle(handle); return closed; }
        }
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern ServiceHandle OpenSCManager(string host, string db, int access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern ServiceHandle OpenService(ServiceHandle manager, string name, int access);
        [DllImport("advapi32.dll")]
        static extern bool CloseServiceHandle(IntPtr handle);
    }
}
