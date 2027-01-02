namespace WGSplit
{
    // One instance per TUN session. The service samples on status and checkpoint
    // requests only. Windows keeps counting while the desktop is closed.
    internal sealed class TunTraffic
    {
        ulong luid;
        bool initialized;
        long lastRx, lastTx, received, sent;

        public void Sample(Status status)
        {
            var row = new InterfaceRow { Luid = luid };
            if (!InterfaceRow.TryReadTun(ref row))
            {
                if (status != null) status.CountersUnavailable = true;
                return;
            }
            luid = row.Luid;
            Observe(row.InOctets, row.OutOctets, status);
        }

        internal void Observe(long rx, long tx, Status status)
        {
            if (initialized)
            {
                received += rx < lastRx ? rx : rx - lastRx;
                sent += tx < lastTx ? tx : tx - lastTx;
            }
            initialized = true;
            lastRx = rx;
            lastTx = tx;
            if (status == null) return;
            status.Received = received;
            status.Sent = sent;
        }
    }
}
