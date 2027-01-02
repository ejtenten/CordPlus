using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

// Scan only the code section. A match is usable after checking uniqueness,
// function boundaries for alternate patterns, and the graph of call targets.
internal sealed partial class PhoenixLayout
{
    sealed class Point
    {
        internal readonly string Kind, Name;
        internal readonly int Rva, Left, Size, KeyOffset, Target;
        internal readonly ulong Key;
        readonly int secondOffset = -1;
        readonly ulong secondKey;
        internal readonly int[] Mask;
        internal readonly byte[] Digest;
        internal int Found, Hits;
        internal bool UsedBody;
        internal long Destination;
        internal Point Next, Body;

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
            if (fields.Length == 12)
            {
                secondOffset = int.Parse(fields[10]);
                secondKey = BitConverter.ToUInt64(Hex(fields[11]), 0);
                if (secondOffset < 0 || secondOffset > Size - 8)
                    throw new InvalidDataException("Invalid Phoenix search offset.");
            }
            else if (fields.Length != 10) throw new InvalidDataException("Invalid Phoenix map.");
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
            if (secondOffset >= 0 && BitConverter.ToUInt64(text, start + secondOffset) != secondKey) return;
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

    IEnumerable<Point> Patterns()
    {
        foreach (var point in points)
        {
            yield return point;
            if (point.Body != null) yield return point.Body;
        }
    }

    void Scan(Stream file, int length, SHA256 sha)
    {
        // Multi-pattern Horspool. The trailing pair of an eight-byte
        // window rules out up to seven starts without touching their keys.
        var heads = new Point[65536];
        var advance = new byte[heads.Length];
        for (int i = 0; i < advance.Length; i++) advance[i] = 7;
        int maxSize = 0;
        foreach (var p in Patterns())
        {
            for (int j = 0; j < 6; j++)
            {
                int pair = (ushort)(p.Key >> (j * 8));
                if (advance[pair] > 6 - j) advance[pair] = (byte)(6 - j);
            }
            int i = (ushort)(p.Key >> 48);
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
            for (int i = position - offset; i < limit;)
            {
                int pair = text[i + 6] | text[i + 7] << 8;
                int start = i;
                i += advance[pair];
                var p = heads[pair];
                if (p == null) continue;
                ulong key = BitConverter.ToUInt64(text, start);
                for (; p != null; p = p.Next)
                    if (p.Key == key) p.Match(text, start - p.KeyOffset, count, offset, sha, scratch);
            }
        }
    }

    // The fallback must begin and end exactly where the x64 exception
    // directory says it does. Never infer a function from a nearby address.
    static bool IsFunction(Stream file, byte[] header, Point body)
    {
        const int section = 0x1f8, stride = 12;
        int raw = Int(header, section + 20), size = Int(header, 0x11c);
        if (Long(header, section) != 0x61746164702eL || Int(header, 0x118) != Int(header, section + 12) ||
            size <= 0 || size != Int(header, section + 8) || size > Int(header, section + 16) ||
            size % stride != 0 || raw < 0 || raw > file.Length - size || raw > int.MaxValue - size)
            return false;
        int low = 0, high = size / stride;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            byte[] entry = ReadAt(file, raw + mid * stride, stride);
            int begin = Int(entry, 0);
            if (begin == body.Found) return Int(entry, 4) == begin + body.Size;
            if (begin < body.Found) low = mid + 1;
            else high = mid;
        }
        return false;
    }

    bool Resolve(Stream file, byte[] header, TextWriter report)
    {
        var unique = new HashSet<int>();
        foreach (var p in points)
        {
            // Ambiguity is final. Only replace a missing dependency, never a site.
            if (p.Hits == 0 && p.Body != null)
            {
                if (p.Body.Hits > 1) p.Hits = 2;
                else if (p.Body.Hits == 1 && IsFunction(file, header, p.Body))
                {
                    p.Hits = 1;
                    p.Found = p.Body.Found;
                    p.UsedBody = true;
                    if (report != null) report.WriteLine("Whole function verified: " + p.Name);
                }
            }
            bool site = p.Kind == "site";
            if (site) Sites++; else Hosts++;
            if (p.Hits == 1 && unique.Add(p.Found))
            {
                locations.Add(p.Rva, p.Found);
                if (site) Matched++; else ResolvedHosts++;
            }
            else if (p.Hits > 0) { p.Hits = 2; Ambiguous++; }
            if (report != null)
                report.WriteLine("{0} {1} {2:X8} {3}", p.Kind, p.Name, p.Rva,
                    p.Hits == 1 ? p.Found.ToString("X8") : p.Hits == 0 ? "missing" : "ambiguous");
        }
        return (locations.Count == points.Count || IsolateMissingSites()) && VerifyTargets(report);
    }

    bool VerifyTargets(TextWriter report)
    {
        foreach (var p in points)
        {
            if (p.Name == "ChannelMember")
            {
                // Both name branches must belong to the same verified
                // view_rows frame that saves UserId at rbp + 0x758.
                const int original = 0x124a7bd9;
                int frame;
                if (!locations.TryGetValue(original, out frame) || p.Found - frame != p.Rva - original)
                    return false;
            }
            if (p.UsedBody && p.Name == "AlternateFrame")
            {
                // A movable displacement in the body digest is valid only
                // at the independently matched AlternateChatTime call.
                int call;
                const int original = 0x5f0e477;
                if (!omitted.Contains(original) &&
                    (!locations.TryGetValue(original, out call) || call - p.Found != original - p.Rva))
                    return false;
            }
            if (p.Target == 0 || p.Hits == 0) continue;
            int target = p.Target;
            if (Portable && target >= DataStart + Bias)
            {
                if (p.Destination < 0 || p.Destination > int.MaxValue || locations.ContainsKey(target)) return false;
                locations.Add(target, (int)p.Destination);
                continue;
            }
            if (target < DataStart + Bias && !locations.TryGetValue(p.Target, out target)) return false;
            if (p.Destination != target)
            {
                if (report != null) report.WriteLine("Unexpected destination: " + p.Name);
                return false;
            }
        }
        // Overlapping windows (including returns into a modified function)
        // must agree on their translation.
        foreach (var a in points)
            foreach (var b in points)
                if (a.Hits == 1 && b.Hits == 1 &&
                    b.Rva >= a.Rva - a.Left && b.Rva < a.Rva - a.Left + a.Size &&
                    b.Found - a.Found != b.Rva - a.Rva)
                {
                    if (report != null) report.WriteLine("Inconsistent locations: {0}, {1}", a.Name, b.Name);
                    return false;
                }
        return true;
    }
}
