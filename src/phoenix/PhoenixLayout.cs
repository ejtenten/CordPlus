using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// Coordinates in the reference map are RVAs. The search is confined to the
// Phoenix x64 code section. A partial match is useful only for diagnostics.
internal sealed partial class PhoenixLayout
{
    const int TextRva = 0x1000, TextStart = 0x400, Bias = TextRva - TextStart;
    readonly int DataStart, DataEnd;
    internal readonly bool Modern, Latest;
    readonly Dictionary<int, int> locations = new Dictionary<int, int>();
    readonly List<Point> points = new List<Point>();
    string headerHash, dataHash;
    internal bool Compatible { get; private set; }
    internal int Sites, Matched, Ambiguous, Hosts, ResolvedHosts;
    internal string Summary
    {
        get { return Matched + "/" + Sites + " sites, " + ResolvedHosts + "/" + Hosts + " dependencies"; }
    }

    sealed class Point
    {
        internal readonly string Kind, Name;
        internal readonly int Rva, Left, Size, KeyOffset, Target;
        internal readonly ulong Key;
        internal readonly int[] Mask;
        internal readonly byte[] Digest;
        internal int Found, Hits;
        internal long Destination;
        internal Point Next;

        internal Point(string[] fields)
        {
            Kind = fields[0];
            Name = fields[1];
            Rva = Convert.ToInt32(fields[2], 16);
            Left = int.Parse(fields[3]);
            Size = int.Parse(fields[4]);
            KeyOffset = int.Parse(fields[5]);
            Key = BitConverter.ToUInt64(Hex(fields[6]), 0);
            Digest = Hex(fields[7]);
            Mask = fields[8] == "-" ? new int[0] : Array.ConvertAll(fields[8].Split(','), int.Parse);
            Target = Convert.ToInt32(fields[9], 16);
        }

        static byte[] Hex(string text)
        {
            var bytes = new byte[text.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(text.Substring(i * 2, 2), 16);
            return bytes;
        }

        internal void Match(byte[] text, int start, int count, int offset, SHA256 sha, byte[] scratch)
        {
            if (start < 0 || start > count - Size || Hits >= 2) return;
            Buffer.BlockCopy(text, start, scratch, 0, Size);
            foreach (int i in Mask) Array.Clear(scratch, i, 4);
            byte[] hash = sha.ComputeHash(scratch, 0, Size);
            for (int i = 0; i < hash.Length; i++)
                if (hash[i] != Digest[i]) return;
            Found = TextRva + offset + start + Left;
            if (Target != 0)
            {
                int length = Name == "Gear" || Name == "NextCategory" ? 7 : 5;
                Destination = (long)Found + length + BitConverter.ToInt32(text, start + Left + length - 4);
            }
            Hits++;
        }
    }

    PhoenixLayout(bool modern, bool latest)
    {
        Modern = modern;
        Latest = latest;
        DataStart = latest ? 0x1410BC00 : modern ? 0x13080600 : 0x115F6400;
        DataEnd = latest ? 0x20665A00 : modern ? 0x1E715200 : 0x1C7E1E00;
        string resource = latest ? "CordPlus.PhoenixMap101989" : modern ? "CordPlus.PhoenixMap101652" : "CordPlus.PhoenixMap";
        using (var stream = typeof(PhoenixLayout).Assembly.GetManifestResourceStream(resource))
        using (var reader = new StreamReader(stream))
        {
            headerHash = reader.ReadLine().Split(' ')[1];
            dataHash = reader.ReadLine().Split(' ')[1];
            string line;
            while ((line = reader.ReadLine()) != null)
                points.Add(new Point(line.Split(' ')));
        }
    }

    internal static PhoenixLayout Read(string path, TextWriter report = null)
    {
        using (var file = File.OpenRead(path))
        using (var input = new BinaryReader(file))
        using (var sha = SHA256.Create())
        {
            byte[] header = input.ReadBytes(TextStart);
            if (header.Length < TextStart || header[0] != 'M' || header[1] != 'Z' ||
                BitConverter.ToInt32(header, 0x3c) != 0x78 || BitConverter.ToInt32(header, 0x78) != 0x4550 ||
                BitConverter.ToUInt16(header, 0x7c) != 0x8664 ||
                BitConverter.ToInt32(header, 0x18c) != TextRva ||
                BitConverter.ToInt32(header, 0x194) != TextStart) return null;
            int length = BitConverter.ToInt32(header, 0x190);
            if (length <= 0 || length > 512 * 1024 * 1024 || length > file.Length - TextStart) return null;
            // Choose the closest reference for diagnostics. A matching section
            // size is never sufficient for an installation.
            var layout = new PhoenixLayout(length >= (0x115F6000 + 0x13080200) / 2,
                length >= (0x13080200 + 0x1410B800) / 2);
            if (report != null) report.WriteLine("Reference Phoenix " +
                (layout.Latest ? "2.0.101989" : layout.Modern ? "2.0.101652" : "2.0.101321"));
            layout.Portable = layout.Latest && length != 0x1410B800;
            bool complete = layout.Search(file, length, sha, report);
            if (layout.Portable)
            {
                bool portable = complete && layout.CheckPortable(file, header, sha);
                layout.Compatible = portable;
                if (report != null)
                    report.WriteLine("{0}. Relocated sections and data: {1}. Full match: {1}", layout.Summary, portable);
                return layout;
            }
            // A rebuild can change the timestamp, checksum and certificate.
            Array.Clear(header, 0x80, 4);
            Array.Clear(header, 0xd0, 4);
            Array.Clear(header, 0x120, 8);
            bool geometry = HexDigest(sha.ComputeHash(header)) == layout.headerHash;
            layout.Compatible = complete && geometry && file.Length >= layout.DataEnd &&
                layout.SameData(file, sha) && (!layout.Latest || layout.CheckCopyTable(file, 0x1410D000, 0x1410BC00, 0xC438800));
            if (report != null)
                report.WriteLine("{0}. PE layout: {1}. Full match: {2}", layout.Summary, geometry, layout.Compatible);
            return layout;
        }
    }

    static string HexDigest(byte[] bytes)
    {
        return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
    }

    bool SameData(Stream file, SHA256 sha)
    {
        file.Position = DataStart;
        byte[] buffer = new byte[1024 * 1024];
        for (int remaining = DataEnd - DataStart; remaining > 0;)
        {
            int n = file.Read(buffer, 0, Math.Min(remaining, buffer.Length));
            if (n == 0) return false;
            // LLD embeds the build timestamp in each debug record and a
            // build ID in the PDB signature. Keep the directory, type, path,
            // table entries and every other byte of the data section exact.
            if (Latest)
            {
                int start = DataEnd - remaining;
                MaskDebug(buffer, start, n, 0x1ADF465C, 4);
                MaskDebug(buffer, start, n, 0x1ADF4678, 4);
                MaskDebug(buffer, start, n, 0x1ADF4694, 8);
            }
            sha.TransformBlock(buffer, 0, n, null, 0);
            remaining -= n;
        }
        sha.TransformFinalBlock(buffer, 0, 0);
        return HexDigest(sha.Hash) == dataHash;
    }

    static void MaskDebug(byte[] buffer, int start, int count, int offset, int size)
    {
        int left = Math.Max(start, offset), right = Math.Min(start + count, offset + size);
        if (right > left) Array.Clear(buffer, left - start, right - left);
    }

    bool Search(Stream file, int length, SHA256 sha, TextWriter report)
    {
        // One linear pass, grouping search keys by the first two bytes.
        var heads = new Point[65536];
        int maxSize = 0;
        foreach (var p in points)
        {
            int i = (ushort)p.Key;
            p.Next = heads[i];
            heads[i] = p;
            maxSize = Math.Max(maxSize, p.Size);
        }
        var scratch = new byte[maxSize];
        // Include both sides of each search key at a chunk boundary, but
        // count the key only once. Memory use is independent of the EXE size.
        const int chunk = 4 * 1024 * 1024;
        var text = new byte[chunk + maxSize * 2];
        for (int position = 0; position < length; position += chunk)
        {
            int offset = Math.Max(0, position - maxSize);
            int count = Math.Min(length, position + chunk + maxSize) - offset;
            int limit = Math.Min(count - 7, position + chunk - offset);
            file.Position = TextStart + offset;
            for (int read = 0; read < count;)
            {
                int n = file.Read(text, read, count - read);
                if (n == 0) throw new EndOfStreamException();
                read += n;
            }
            for (int i = position - offset; i < limit; i++)
            {
                var p = heads[text[i] | text[i + 1] << 8];
                if (p == null) continue;
                ulong key = BitConverter.ToUInt64(text, i);
                for (; p != null; p = p.Next)
                    if (p.Key == key) p.Match(text, i - p.KeyOffset, count, offset, sha, scratch);
            }
        }
        var unique = new HashSet<int>();
        foreach (var p in points)
        {
            bool site = p.Kind == "site";
            if (site) Sites++; else Hosts++;
            if (p.Hits == 1 && unique.Add(p.Found))
            {
                locations.Add(p.Rva, p.Found);
                if (site) Matched++; else ResolvedHosts++;
            }
            else if (p.Hits > 1) Ambiguous++;
            if (report != null)
                report.WriteLine("{0} {1} {2:X8} {3}", p.Kind, p.Name, p.Rva,
                    p.Hits == 1 ? p.Found.ToString("X8") : p.Hits == 0 ? "missing" : "ambiguous");
        }
        if (locations.Count != points.Count) return false;
        foreach (var p in points)
        {
            if (p.Target == 0) continue;
            int target = p.Target;
            if (Portable && target >= DataStart + Bias)
            {
                if (p.Destination < 0 || p.Destination > int.MaxValue || locations.ContainsKey(target)) return false;
                locations.Add(target, (int)p.Destination);
                continue;
            }
            if (target < DataStart + Bias && !locations.TryGetValue(p.Target, out target)) return false;
            if (p.Destination != target) return false;
        }
        // Overlapping windows (including returns into a modified function)
        // must agree on their translation.
        foreach (var a in points)
            foreach (var b in points)
                if (b.Rva >= a.Rva - a.Left && b.Rva < a.Rva - a.Left + a.Size &&
                    b.Found - a.Found != b.Rva - a.Rva) return false;
        return true;
    }

    int Delta(int rva)
    {
        if (!Compatible) throw new InvalidDataException("Incomplete Phoenix layout.");
        return locations[rva] - rva;
    }

    internal static void WriteSite(FileStream file, PhoenixLayout layout, int position, byte[] data)
    {
        int delta = layout == null ? 0 : layout.Delta(position + Bias);
        if (layout != null && (delta != 0 || layout.Portable) && data.Length >= 5)
        {
            int relative = checked(BitConverter.ToInt32(data, 1) - delta + (layout.Portable ? layout.UiShift : 0));
            Buffer.BlockCopy(BitConverter.GetBytes(relative), 0, data, 1, 4);
        }
        file.Position = position + delta;
        file.Write(data, 0, data.Length);
    }

    internal void AdjustReference(FileStream file, int position, int rva)
    {
        int delta = Delta(rva);
        if (delta == 0) return;
        byte[] data = new byte[4];
        file.Position = position;
        if (file.Read(data, 0, data.Length) != data.Length) throw new EndOfStreamException();
        file.Position = position;
        file.Write(BitConverter.GetBytes(checked(BitConverter.ToInt32(data, 0) + delta)), 0, 4);
    }

    [DllImport("imagehlp.dll")]
    static extern IntPtr CheckSumMappedFile(IntPtr image, uint length, out uint old, out uint checksum);

    internal static void Checksum(FileStream file)
    {
        file.Flush();
        uint old, sum;
        using (var map = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read,
                   HandleInheritability.None, true))
        using (var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
            if (CheckSumMappedFile(view.SafeMemoryMappedViewHandle.DangerousGetHandle(),
                    checked((uint)file.Length), out old, out sum) == IntPtr.Zero)
                throw new IOException("Unable to calculate the Phoenix checksum.");
        file.Position = 0xd0;
        file.Write(BitConverter.GetBytes(sum), 0, 4);
    }
}
