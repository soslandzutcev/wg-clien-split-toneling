using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;

namespace WGSplit
{
    internal static partial class Tests
    {
        static void InstalledReuseTests(string config)
        {
            string id = Guid.NewGuid().ToString("N");
            var connect = new Request { Command = "connect", Id = id, Config = config,
                Direct = "198.18.1.0/24\n198.18.2.1/32", KeepDirectRoutes = true };
            var disconnect = new Request { Command = "disconnect", ExpectedId = id, KeepDirectRoutes = true };
            var clear = new Request { Command = "clear-routes" };
            var old = IPAddress.Parse("198.18.1.10");
            var shared = IPAddress.Parse("198.18.2.1");
            var added = IPAddress.Parse("198.18.3.8");
            try
            {
                var first = Protocol.Send(connect);
                Assert(first.Active && first.ReusedRoutes == 0 && !DirectRoutes.UsesTunnel(old), "Initial direct policy");
                var idle = Protocol.Send(disconnect);
                Assert(!idle.Active && idle.Retained && !idle.Routed, "Retain only static routes on disconnect");
                Thread.Sleep(6000);
                Assert(Protocol.Send(new Request { Command = "status" }).Retained, "Stable gateway keeps idle routes");
                var warm = Protocol.Send(connect);
                Assert(warm.Active && warm.ReusedRoutes == 2, "Reconnect reuses both prefixes");
                Assert(Protocol.Send(clear).Active, "Clear command leaves an active VPN alone");
                var change = new Request { Command = "switch", Id = Guid.NewGuid().ToString("N"),
                    ExpectedId = id, Config = config, Direct = "198.18.2.1/32\n198.18.3.0/24", KeepDirectRoutes = true };
                var switched = Protocol.Send(change);
                Assert(switched.Active && switched.ReusedRoutes == 1 && DirectRoutes.UsesTunnel(old) &&
                    !DirectRoutes.UsesTunnel(shared) && !DirectRoutes.UsesTunnel(added), "Reconcile a profile switch");
                var off = Protocol.Send(new Request { Command = "disconnect", ExpectedId = change.Id });
                Assert(!off.Active && !off.Retained, "Default disconnect clears routes");
                Assert(Protocol.Send(connect).ReusedRoutes == 0 && Protocol.Send(disconnect).Retained, "Cold reconnect");
                Assert(!Protocol.Send(clear).Retained, "Disable retention while disconnected");
                Assert(Protocol.Send(connect).Active && Protocol.Send(disconnect).Retained, "Retain before path change");
                // Change only the route to the gateway monitor's documentation address.
                // The rest of the runner keeps its ordinary internet access.
                var probe = Profile.Parse("[Interface]\nAddress = 192.0.2.2/32\nPrivateKey = " + Key() +
                    "\n[Peer]\nPublicKey = " + Key() + "\nEndpoint = 127.0.0.1:51828\nAllowedIPs = 192.0.2.1/32\n");
                string stage = "";
                try
                {
                    Tunnel.Start(probe, null, LocalNetworks.Capture(), Guid.NewGuid().ToString("N"), ref stage);
                    Thread.Sleep(6500);
                    var changed = Protocol.Send(new Request { Command = "status" });
                    Assert(changed.State == "off" && !changed.Retained, "Changed gateway probe invalidates idle routes");
                }
                finally { Tunnel.Stop(); }
                Console.WriteLine("Idle route cleanup after a simulated gateway change verified.");
                Assert(Protocol.Send(connect).Active && Protocol.Send(disconnect).Retained, "Retain before service stop");
                using (var service = new System.ServiceProcess.ServiceController(Protocol.Service))
                {
                    service.Stop();
                    service.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(60));
                    service.Start();
                    service.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                }
                var reset = Protocol.Send(connect);
                Assert(reset.Active && reset.ReusedRoutes == 0, "Service restart clears retained state");
                Console.WriteLine("Installed route retention, profile switch, opt-out and service restart verified.");
            }
            finally
            {
                var current = Protocol.Send(new Request { Command = "status" });
                Protocol.Send(new Request { Command = "disconnect", ExpectedId = current.Id });
            }
        }

        static void MeasureRoutes(string label, Action action)
        {
            int pid;
            bool observe = int.TryParse(Environment.GetEnvironmentVariable("WG_WCM_PID"), out pid);
            using (var process = observe ? Process.GetProcessById(pid) : null)
            {
                var before = observe ? process.TotalProcessorTime : TimeSpan.Zero;
                var watch = Stopwatch.StartNew();
                action();
                watch.Stop();
                Console.WriteLine("ROUTES {0}: {1:F2} ms", label, watch.Elapsed.TotalMilliseconds);
                if (observe)
                {
                    process.Refresh();
                    var delta = process.TotalProcessorTime - before;
                    Console.WriteLine("ROUTES WCM host during {0}: {1:F0} CPU ms", label, delta.TotalMilliseconds);
                }
            }
        }

        static void ObserveWcm(string label)
        {
            int pid;
            if (!int.TryParse(Environment.GetEnvironmentVariable("WG_WCM_PID"), out pid)) return;
            using (var process = Process.GetProcessById(pid))
            {
                var before = process.TotalProcessorTime;
                var watch = Stopwatch.StartNew();
                Thread.Sleep(5000);
                process.Refresh();
                var delta = process.TotalProcessorTime - before;
                Console.WriteLine("ROUTES WCM host {0}: {1:F0} CPU ms over {2} ms",
                    label, delta.TotalMilliseconds, watch.ElapsedMilliseconds);
            }
        }

        static RoutingPolicy BenchmarkPolicy(Profile profile, int start, int count)
        {
            var addresses = Enumerable.Range(start, count)
                .Select(i => "198.18." + (i / 256) + "." + (i % 256) + "/32");
            var result = new RoutingPolicy(profile, string.Join("\n", addresses));
            return result;
        }

        static void RouteReuseTests()
        {
            Assert(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
                Environment.GetEnvironmentVariable("WG_TEST_ENV") == "github-hosted", "Requires disposable CI");
            string config = "[Interface]\nAddress = 198.19.255.254/32\nPrivateKey = " + Key() +
                "\n[Peer]\nPublicKey = " + Key() + "\nEndpoint = 127.0.0.1:51828\nAllowedIPs = 198.18.0.0/15\n";
            var competitor = Profile.Parse(config);
            var profile = Profile.Parse(config.Replace("198.18.0.0/15", "0.0.0.0/0")
                .Replace("[Peer]", "DNS = 1.1.1.1\n[Peer]"));
            int size = Country.All["RU"].Count;
            const int shift = 120;
            Assert(size > shift && size + shift < 65535, "Invalid benchmark size");
            var original = BenchmarkPolicy(profile, 1, size);
            var updated = BenchmarkPolicy(profile, 1 + shift, size);
            var local = LocalNetworks.Capture();
            var retained = IPAddress.Parse("198.18.0.200");
            var removed = IPAddress.Parse("198.18.0.1");
            var added = IPAddress.Parse("198.18." + (size + 1) / 256 + "." + (size + 1) % 256);
            Console.WriteLine("ROUTES {0} synthetic /32 hosts, {1} replacements", size, shift);
            ObserveWcm("idle");
            try
            {
                var cold = new DirectRoutes(original, local);
                MeasureRoutes("cold install", delegate { cold.Stage(); });
                Assert(cold.Close(true) && cold.GatewayStillCurrent(), "Could not retain benchmark routes");
                ObserveWcm("after install");
                var warm = new DirectRoutes(original, local, true);
                MeasureRoutes("warm reconcile", delegate { warm.Stage(true); });
                Assert(warm.Reused == size && warm.Close(true), "Warm path rewrote routes");
                ObserveWcm("after warm check");
                var delta = new DirectRoutes(updated, local, true);
                MeasureRoutes("incremental update", delegate { delta.Stage(true); });
                Assert(delta.Reused == size - shift && delta.Close(true), "Incorrect change count");
                using (var routes = new DirectRoutes(updated, local, true))
                {
                    routes.Stage(true);
                    Assert(routes.Reused == size, "Update was not idempotent");
                    string stage = "";
                    Tunnel.Start(competitor, null, local, Guid.NewGuid().ToString("N"), ref stage);
                    Assert(SpinWait.SpinUntil(() => DirectRoutes.UsesTunnel(removed), 5000),
                        "Removed host did not follow the competing VPN route");
                    Assert(!DirectRoutes.UsesTunnel(retained) && !DirectRoutes.UsesTunnel(added),
                        "Expected a more specific Direct route to override the competing VPN");
                    Console.WriteLine("ROUTES conflict confirmed: retained Direct hosts override the VPN /15.");
                    MeasureRoutes("full cleanup", routes.Dispose);
                    Assert(DirectRoutes.UsesTunnel(retained) && DirectRoutes.UsesTunnel(added),
                        "Competing route was not restored by cleanup");
                    Console.WriteLine("ROUTES VPN path restored after cleanup.");
                }
            }
            finally { Tunnel.Stop(); DirectRoutes.Recover(); }
            ObserveWcm("after cleanup");
        }
    }
}
