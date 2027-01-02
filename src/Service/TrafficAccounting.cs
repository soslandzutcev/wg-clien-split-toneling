using System;
using System.Threading;

namespace WGSplit
{
    internal sealed partial class TrafficController
    {
        public readonly object SyncRoot = new object();
        TrafficMeter meter;
        string cachedId;
        Timer checkpoint;
        const int Hour = 60 * 60 * 1000;

        internal static int Delay(DateTime local)
        {
            // Take a sample just before the local date changes, including when the UI is closed.
            double untilBoundary = (local.Date.AddDays(1) - local).TotalMilliseconds - 500;
            int delay = untilBoundary < 1000 ? Hour : (int)Math.Min(Hour, untilBoundary);
            return delay;
        }

        void BeginSession()
        {
            checkpoint = new Timer(Checkpoint, null, Delay(DateTime.Now), Timeout.Infinite);
        }

        void Checkpoint(object unused)
        {
            lock (SyncRoot)
            {
                if (checkpoint == null) return;
                SaveSession();
                checkpoint.Change(Delay(DateTime.Now), Timeout.Infinite);
            }
        }

        void EndSession()
        {
            if (checkpoint == null) return;
            checkpoint.Dispose();
            checkpoint = null;
            SaveSession();
            if (meter != null) meter.ResetSession();
            else cachedId = null;
        }

        void SaveSession()
        {
            var status = Tunnel.Inspect();
            AttachUsage(status, null);
            if (meter != null) meter.Save();
        }

        void AttachUsage(Status status, string selected)
        {
            Guid id;
            if (!Guid.TryParseExact(status.Active ? status.Id : selected, "N", out id)) return;
            string key = id.ToString("N");
            if (cachedId != key)
            {
                try
                {
                    if (meter != null) meter.Save();
                    meter = TrafficMeter.Load(key);
                    cachedId = key;
                }
                // Failed storage must never interrupt a tunnel or overwrite unreadable statistics.
                catch (Exception)
                {
                    // Avoid repeated registry reads on every UI tick. Retry on the next session.
                    meter = null;
                    cachedId = key;
                }
            }
            if (meter == null) return;
            if (!status.CountersUnavailable && status.State != "failed") meter.Read(DateTime.Today, status.Received, status.Sent);
            status.Usage = meter.Snapshot();
        }
    }
}
