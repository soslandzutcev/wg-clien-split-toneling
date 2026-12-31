using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace WGSplit
{
    // One cached profile. All calls are serialized by the broker, including the checkpoint timer.
    internal sealed class TrafficMeter
    {
        // Bind the store to the account authorized on the broker pipe, even after an MSI reinstall.
        public static string StorePath { private get; set; }
        readonly Traffic totals;
        DateTime day;
        long lastRx, lastTx;
        bool dirty;

        internal TrafficMeter(string id, DateTime date)
        {
            totals = new Traffic { ProfileId = id };
            day = date.Date;
        }

        public static TrafficMeter Load(string id)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(StorePath))
            {
                object value = key == null ? null : key.GetValue(id);
                var meter = value == null ? new TrafficMeter(id, DateTime.Today) : Decode(id, (byte[])value);
                return meter;
            }
        }

        public static void Remove(string id)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(StorePath, true))
                if (key != null) key.DeleteValue(id, false);
        }

        internal static TrafficMeter Decode(string id, byte[] bytes)
        {
            var data = ProtectedData.Unprotect(bytes, new Guid(id).ToByteArray(), DataProtectionScope.CurrentUser);
            using (var reader = new BinaryReader(new MemoryStream(data)))
            {
                if (data.Length != 57 || reader.ReadByte() != 1) throw new InvalidDataException();
                var meter = new TrafficMeter(id, new DateTime(reader.ReadInt64()));
                var t = meter.totals;
                t.TodayRx = reader.ReadInt64();
                t.TodayTx = reader.ReadInt64();
                t.MonthRx = reader.ReadInt64();
                t.MonthTx = reader.ReadInt64();
                t.TotalRx = reader.ReadInt64();
                t.TotalTx = reader.ReadInt64();
                return meter;
            }
        }

        internal byte[] Encode()
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer))
            {
                writer.Write((byte)1);
                writer.Write(day.Ticks);
                writer.Write(totals.TodayRx);
                writer.Write(totals.TodayTx);
                writer.Write(totals.MonthRx);
                writer.Write(totals.MonthTx);
                writer.Write(totals.TotalRx);
                writer.Write(totals.TotalTx);
                var data = ProtectedData.Protect(buffer.ToArray(), new Guid(totals.ProfileId).ToByteArray(),
                    DataProtectionScope.CurrentUser);
                return data;
            }
        }

        public void Save()
        {
            if (!dirty) return;
            try
            {
                using (var key = Registry.LocalMachine.CreateSubKey(StorePath))
                    key.SetValue(totals.ProfileId, Encode(), RegistryValueKind.Binary);
                dirty = totals.SaveFailed = false;
            }
            catch (Exception) { totals.SaveFailed = true; }
        }

        public Traffic Snapshot()
        {
            var result = new Traffic {
                ProfileId = totals.ProfileId, SaveFailed = totals.SaveFailed,
                TodayRx = totals.TodayRx, TodayTx = totals.TodayTx,
                MonthRx = totals.MonthRx, MonthTx = totals.MonthTx,
                TotalRx = totals.TotalRx, TotalTx = totals.TotalTx
            };
            return result;
        }

        public void ResetSession()
        {
            lastRx = lastTx = 0;
        }

        public Traffic Read(DateTime date, long received, long sent)
        {
            if (day != date.Date)
            {
                if (day.Year != date.Year || day.Month != date.Month)
                    totals.MonthRx = totals.MonthTx = 0;
                totals.TodayRx = totals.TodayTx = 0;
                day = date.Date;
            }

            // WireGuardNT exposes absolute byte counts for the lifetime of the adapter.
            long rx = received >= lastRx ? received - lastRx : received;
            long tx = sent >= lastTx ? sent - lastTx : sent;
            lastRx = received;
            lastTx = sent;
            if (rx != 0 || tx != 0)
            {
                totals.TodayRx += rx;
                totals.TodayTx += tx;
                totals.MonthRx += rx;
                totals.MonthTx += tx;
                totals.TotalRx += rx;
                totals.TotalTx += tx;
                dirty = true;
            }
            return totals;
        }
    }
}
