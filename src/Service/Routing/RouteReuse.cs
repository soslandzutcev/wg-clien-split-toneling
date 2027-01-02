using System;
using System.Collections.Generic;
using System.IO;

namespace WGSplit
{
    internal sealed partial class DirectRoutes
    {
        public int Reused { get; private set; }

        // A lookup only. No DNS requests or packets are sent while disconnected.
        // A changed default path invalidates the cache. A second VPN can still
        // install more specific paths, so the UI warns before retaining routes.
        public bool GatewayStillCurrent()
        {
            var probe = new SocketAddress { Family = 2, Address = 0x010200C0 }; // 192.0.2.1
            Row best;
            SocketAddress source;
            uint index;
            bool current = GetBestInterface(probe.Address, out index) == 0 &&
                GetBestRoute2(IntPtr.Zero, index, IntPtr.Zero, ref probe, 0, out best, out source) == 0 &&
                best.Luid == targetLuid && best.Next.Address == targetHop && best.Length == 0;
            return current;
        }

        static ulong RouteKey(uint address, byte length)
        {
            ulong key = ((ulong)address << 8) | length;
            return key;
        }

        static HashSet<ulong> ReadKeys(BinaryReader reader)
        {
            var keys = new HashSet<ulong>();
            while (reader.BaseStream.Position + 5 <= reader.BaseStream.Length)
                keys.Add(RouteKey(reader.ReadUInt32(), reader.ReadByte()));
            return keys;
        }

        void Reconcile(IEnumerable<ulong> desired)
        {
            HashSet<ulong> previous;
            using (var reader = new BinaryReader(File.OpenRead(Journal)))
            {
                ulong luid = reader.ReadUInt64();
                uint hop = reader.ReadUInt32();
                previous = luid == targetLuid && hop == targetHop ? ReadKeys(reader) : null;
            }
            if (previous == null)
            {
                Recover();
                StageNew(desired);
                return;
            }

            var missing = new HashSet<ulong>(desired);
            var owned = new HashSet<ulong>();
            foreach (var entry in Snapshot(targetLuid, targetHop))
            {
                ulong key = RouteKey(entry.Destination.Address, entry.Length);
                if (!previous.Contains(key)) continue;
                if (missing.Remove(key))
                {
                    owned.Add(key);
                    continue;
                }
                var stale = entry;
                uint result = DeleteIpForwardEntry2(ref stale);
                if (result != 0 && result != 1168) throw new IOException("Could not remove a previous Direct route.");
            }
            Reused = owned.Count;
            if (missing.Count == 0 && previous.Count == Reused) return;

            // Keep the original journal recoverable through a partial update.
            // Never adopt identical routes that Windows reports as already present.
            if (missing.Count != 0)
            {
                using (var file = new FileStream(Journal, FileMode.Append, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(file))
                {
                    foreach (ulong key in missing)
                    {
                        if (Install(writer, (uint)(key >> 8), (byte)key)) owned.Add(key);
                        if (file.Position % 320 < 5) writer.Flush();
                    }
                    writer.Flush();
                    file.Flush(true);
                }
            }

            string temp = Journal + ".tmp";
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(file))
            {
                writer.Write(targetLuid);
                writer.Write(targetHop);
                foreach (ulong key in owned)
                {
                    writer.Write((uint)(key >> 8));
                    writer.Write((byte)key);
                }
                writer.Flush();
                file.Flush(true);
            }
            File.Replace(temp, Journal, null);
        }
    }
}
