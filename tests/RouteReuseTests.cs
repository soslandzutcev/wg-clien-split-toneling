using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace WGSplit
{
    // Test assembly only. The disposable host starts with an empty benchmark range.
    internal sealed partial class DirectRoutes
    {
        static bool BenchmarkHost(uint address)
        {
            bool valid = (address & 0xffff) == 0x12c6; // 198.18.x.x in the Windows row
            return valid;
        }

        internal int ReconcileBenchmark(RoutingPolicy requested, bool verifyEach = false)
        {
            var current = gateway;
            if (GetIpForwardEntry2(ref current) != 0 || targetLuid != gateway.Luid ||
                targetHop != gateway.Next.Address || requested.Rules.DefaultDirect)
                throw new IOException("Direct gateway unavailable or incompatible.");

            var wanted = new HashSet<uint>();
            foreach (var prefix in requested.Exceptions)
            {
                uint address = unchecked((uint)IPAddress.HostToNetworkOrder((int)prefix.Network));
                if (!BenchmarkHost(address) || prefix.Length != 32 || lan.Overrides(prefix.Network, 32))
                    throw new InvalidDataException("Expected isolated benchmark hosts.");
                wanted.Add(address);
            }
            var owned = new HashSet<uint>();
            using (var reader = new BinaryReader(File.OpenRead(Journal)))
            {
                if (reader.ReadUInt64() != targetLuid || reader.ReadUInt32() != targetHop)
                    throw new IOException("Gateway changed.");
                while (reader.BaseStream.Position < reader.BaseStream.Length)
                {
                    uint address = reader.ReadUInt32();
                    if (!BenchmarkHost(address) || reader.ReadByte() != 32) throw new InvalidDataException();
                    owned.Add(address);
                }
            }
            var live = Snapshot(targetLuid, targetHop)
                .Where(r => r.Length == 32 && owned.Contains(r.Destination.Address)).ToArray();
            int writes = 0;
            foreach (var row in live)
            {
                if (wanted.Remove(row.Destination.Address)) continue;
                if (verifyEach)
                {
                    if (!Remove(row)) throw new IOException("Could not remove stale route.");
                }
                else
                {
                    // Same snapshot-based deletion as DirectRoutes.Recover. Only on a
                    // disposable host with exclusive ownership of the benchmark range.
                    var entry = row;
                    if (DeleteIpForwardEntry2(ref entry) != 0) throw new IOException("Snapshot deletion failed.");
                }
                writes++;
            }
            if (wanted.Count != 0)
            {
                // Append for recovery during this one experiment. No entries are shared with other apps.
                using (var file = new FileStream(Journal, FileMode.Append, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(file))
                {
                    foreach (uint address in wanted)
                    {
                        long position = file.Position;
                        Install(writer, address, 32);
                        if (position == file.Position) throw new IOException("Unexpected existing route.");
                        writes++;
                    }
                    writer.Flush();
                    file.Flush(true);
                }
            }
            return writes;
        }
    }

    internal static partial class Tests
    {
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
                using (var routes = new DirectRoutes(original, local))
                {
                    MeasureRoutes("cold install", routes.Stage);
                    ObserveWcm("after install");
                    MeasureRoutes("warm reconcile, 0 writes", delegate {
                        Assert(routes.ReconcileBenchmark(original) == 0, "Warm path rewrote routes");
                    });
                    ObserveWcm("after warm check");
                    MeasureRoutes("incremental update with per-row check", delegate {
                        Assert(routes.ReconcileBenchmark(updated, true) == shift * 2, "Incorrect change count");
                    });
                    MeasureRoutes("reverse update from snapshot", delegate {
                        Assert(routes.ReconcileBenchmark(original) == shift * 2, "Incorrect rollback count");
                    });
                    MeasureRoutes("incremental update from snapshot", delegate {
                        Assert(routes.ReconcileBenchmark(updated) == shift * 2, "Incorrect change count");
                    });
                    Assert(routes.ReconcileBenchmark(updated) == 0, "Update was not idempotent");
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
            finally { Tunnel.Stop(); }
            ObserveWcm("after cleanup");
        }
    }
}
