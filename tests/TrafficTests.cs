using System;
using System.Diagnostics;
using System.Security.Cryptography;

namespace WGSplit
{
    internal static partial class Tests
    {
        static void TrafficTests()
        {
            string id = Guid.NewGuid().ToString("N");
            var date = new DateTime(2026, 12, 30, 23, 58, 0);
            var meter = new TrafficMeter(id, date);
            meter.Read(date, 120, 45);
            var t = meter.Read(date, 120, 45);
            Assert(t.TodayRx == 120 && t.MonthTx == 45 && t.TotalTx == 45, "Identical samples do not double count");
            var previous = meter.Snapshot();
            t = meter.Read(date.AddDays(1), 200, 70);
            Assert(t.TodayRx == 80 && t.TodayTx == 25 && t.MonthRx == 200 && previous.TotalRx == 120, "Daily rollover and snapshot");
            t = meter.Read(date.AddDays(2), 300, 90);
            Assert(t.MonthRx == 100 && t.TodayTx == 20 && t.TotalRx == 300, "Month and year rollover");
            t = meter.Read(date.AddDays(2), 2, 1);
            Assert(t.TotalRx == 302 && t.TotalTx == 91, "Adapter counter reset");
            meter.ResetSession();
            t = meter.Read(date.AddDays(2), 50, 5);
            Assert(t.TotalRx == 352 && t.TotalTx == 96, "Reconnection");
            var bytes = meter.Encode();
            t = TrafficMeter.Decode(id, bytes).Read(date.AddDays(3), 0, 0);
            Assert(t.TotalRx == 352 && t.MonthTx == 26 && t.TodayRx == 0, "Encrypted totals after restart");
            try { TrafficMeter.Decode(Guid.NewGuid().ToString("N"), bytes); throw new Exception("Wrong profile"); }
            catch (CryptographicException) { count++; }
            Assert(TrafficController.Delay(date) < 120000 && TrafficController.Delay(date.Date) == 3600000, "Hourly checkpoint and local midnight");
            Assert(Dashboard.FormatBytes(1234567890) == "1.23 GB" && Dashboard.FormatBytes(0) == "0 B", "Traffic formatting");

            const int samples = 100000;
            var watch = Stopwatch.StartNew();
            for (int i = 1; i <= samples; i++)
            {
                meter.Read(date.AddDays(3), i * 100L, i * 10L);
                meter.Snapshot();
            }
            watch.Stop();
            Console.WriteLine("Traffic accounting and snapshot: {0} samples in {1:F2} ms (memory only).",
                samples, watch.Elapsed.TotalMilliseconds);
        }
    }
}
