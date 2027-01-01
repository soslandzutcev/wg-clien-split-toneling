using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;

namespace WGSplit
{
    internal sealed class Broker : ServiceBase
    {
        readonly TrafficController traffic = new TrafficController();
        NamedPipeServerStream pipe;
        volatile bool stopping;

        public Broker()
        {
            ServiceName = Protocol.Service;
            CanShutdown = true;
            AutoLog = false;
        }

        public static void Main()
        {
            TunEngine.PrepareConfigInput();
            Run(new Broker());
        }

        protected override void OnStart(string[] args)
        {
            traffic.Recover();
            var owner = new SecurityIdentifier((string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WGSplit", "Owner", null));
            TrafficMeter.StorePath = @"SOFTWARE\WGSplit\Usage\" + owner.Value;
            var acl = new PipeSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl, AccessControlType.Deny));
            acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(new PipeAccessRule(owner, PipeAccessRights.ReadWrite, AccessControlType.Allow));
            pipe = new NamedPipeServerStream(Protocol.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 8192, 8192, acl);
            new Thread(Serve) { IsBackground = true }.Start();
        }

        void Serve()
        {
            while (!stopping)
            {
                bool connected = false;
                try
                {
                    pipe.WaitForConnection();
                    connected = true;
                    Request request = Protocol.Read<Request>(pipe, 3000);
                    Status answer;
                    lock (traffic.SyncRoot)
                    {
                        if (stopping) break;
                        try { answer = traffic.Handle(request); }
                        catch
                        {
                            answer = new Status { State = "unknown", Error = "Cannot verify the tunnel. Check Windows Services and WireGuard." };
                        }
                    }
                    Protocol.Write(pipe, answer);
                    pipe.ReadAsync(new byte[1], 0, 1).Wait(2000);
                }
                catch { if (!stopping) Thread.Sleep(100); }
                finally
                {
                    try { if (connected) pipe.Disconnect(); }
                    catch (IOException) {}
                    catch (ObjectDisposedException) {}
                }
            }
        }

        protected override void OnStop()
        {
            stopping = true;
            RequestAdditionalTime(60000);
            lock (traffic.SyncRoot)
            {
                pipe.Dispose();
                traffic.Stop();
            }
        }

        protected override void OnShutdown()
        {
            stopping = true;
            lock (traffic.SyncRoot) { traffic.Stop(); }
        }
    }
}
