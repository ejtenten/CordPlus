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
            {
                var point = new Point(line.Split(' '));
                if (point.Kind != "body")
                {
                    points.Add(point);
                    continue;
                }
                var host = points[points.Count - 1];
                if (!latest || host.Kind != "host" || host.Name != point.Name || host.Rva != point.Rva ||
                    host.Body != null || point.Size < host.Size || point.Left != 0 || point.Target != 0)
                    throw new InvalidDataException("Invalid Phoenix function reference.");
                host.Body = point;
            }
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
            layout.Scan(file, length, sha);
            bool complete = layout.Resolve(file, header, report);
            if (layout.Portable)
            {
                bool portable = complete && layout.CheckPortable(file, header, sha);
                layout.Compatible = portable;
                if (report != null)
                    layout.Report(report, "Relocated sections and data", portable);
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
                layout.Report(report, "PE layout", geometry);
            return layout;
        }
    }

    void Report(TextWriter report, string check, bool passed)
    {
        if (Compatible && DisabledPlugin != null)
            report.WriteLine("Disabled plugin: " + DisabledPlugin);
        if (Compatible && LinksUnavailable)
            report.WriteLine("Disabled API: links.removeParams");
        report.WriteLine("{0}. {1}: {2}. Full match: {3}", Summary, check, passed,
            Compatible && DisabledPlugin == null && !LinksUnavailable);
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

    int Delta(int rva)
    {
        if (!Compatible) throw new InvalidDataException("Incomplete Phoenix layout.");
        return locations[rva] - rva;
    }

    internal static void WriteSite(FileStream file, PhoenixLayout layout, int position, byte[] data)
    {
        if (layout != null && layout.Compatible && layout.omitted.Contains(position + Bias)) return;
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
        if (LinksUnavailable && rva == unusedLinkTarget) return;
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
