using System.Runtime.InteropServices;

namespace WGSplit
{
    // Windows x64 MIB_IF_ROW2. Read a single adapter by its index or session LUID.
    [StructLayout(LayoutKind.Explicit, Size = 1352)]
    internal struct InterfaceRow
    {
        [FieldOffset(0)] public ulong Luid;
        [FieldOffset(8)] public uint Index;
        [FieldOffset(1140)] public uint PhysicalMedium;
        [FieldOffset(1152)] public byte Flags;
        [FieldOffset(1208)] public long InOctets;
        [FieldOffset(1280)] public long OutOctets;

        [DllImport("iphlpapi.dll")] static extern uint GetIfEntry2(ref InterfaceRow row);
        [DllImport("iphlpapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint ConvertInterfaceAliasToLuid(string alias, out ulong luid);

        public static bool TryRead(ref InterfaceRow row)
        {
            bool success = GetIfEntry2(ref row) == 0;
            return success;
        }

        public static bool TryReadTun(ref InterfaceRow row)
        {
            if (row.Luid == 0 && ConvertInterfaceAliasToLuid(TunEngine.Name, out row.Luid) != 0)
            {
                row.Luid = 0;
                return false;
            }
            bool success = TryRead(ref row) && row.InOctets >= 0 && row.OutOctets >= 0;
            return success;
        }
    }
}
