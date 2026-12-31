using System;
using System.Collections.Generic;
using System.IO;
using System.Net;

internal static class PackCountries
{
    static long Number(string s)
    {
        byte[] bytes = IPAddress.Parse(s).GetAddressBytes();
        long result = (long)bytes[0] << 24 | (long)bytes[1] << 16 | (long)bytes[2] << 8 | bytes[3];
        return result;
    }

    public static void Main()
    {
        var countries = new SortedDictionary<string, List<byte>>(StringComparer.Ordinal);
        long previous = -1;
        foreach (var line in File.ReadLines(@"build\countries.csv"))
        {
            string[] row = line.Split(',');
            long start = Number(row[0]), end = Number(row[1]);
            if (start <= previous || end < start || row[2].Length != 2) throw new InvalidDataException();
            previous = end;
            List<byte> data;
            if (!countries.TryGetValue(row[2], out data)) countries.Add(row[2], data = new List<byte>());
            while (start <= end)
            {
                long size = 1;
                byte length = 32;
                while (length > 0 && (start & size) == 0 && start + size * 2 - 1 <= end)
                { size *= 2; length--; }
                data.AddRange(BitConverter.GetBytes((uint)start));
                data.Add(length);
                start += size;
            }
        }
        using (var file = new BinaryWriter(File.Create(@"build\countries.bin")))
        {
            file.Write(countries.Count);
            foreach (var entry in countries)
            {
                file.Write(entry.Key);
                file.Write(entry.Value.Count / 5);
                file.Write(entry.Value.ToArray());
            }
        }
        Console.WriteLine("Packed {0} countries and territories.", countries.Count);
    }
}
