using System;
using System.Collections.Generic;

namespace WGSplit
{
    internal sealed class SessionSpeed
    {
        struct Sample
        {
            public double Time;
            public long Received, Sent;
        }

        const double Window = 3;
        readonly List<Sample> samples = new List<Sample>(5);
        string profile;
        public long Down { get; private set; }
        public long Up { get; private set; }

        public void Clear()
        {
            samples.Clear();
            Down = Up = -1;
        }

        public void Add(Status state, double now)
        {
            var next = new Sample { Time = now, Received = state.Received, Sent = state.Sent };
            if (samples.Count > 0)
            {
                var last = samples[samples.Count - 1];
                if (state.Id != profile || now <= last.Time || now - last.Time > Window ||
                    next.Received < last.Received || next.Sent < last.Sent) Clear();
            }
            profile = state.Id;
            samples.Add(next);
            if (samples.Count == 1) { Down = Up = -1; return; }

            // Keep the sample just before the boundary to interpolate across timer jitter.
            double start = now - Window;
            while (samples.Count > 2 && samples[1].Time <= start) samples.RemoveAt(0);
            var first = samples[0];
            var second = samples[1];
            double skip = Math.Max(0, start - first.Time) / (second.Time - first.Time);
            double duration = Math.Min(Window, now - first.Time);
            Down = (long)Math.Round(((next.Received - first.Received) - skip * (second.Received - first.Received)) / duration);
            Up = (long)Math.Round(((next.Sent - first.Sent) - skip * (second.Sent - first.Sent)) / duration);
        }
    }
}
