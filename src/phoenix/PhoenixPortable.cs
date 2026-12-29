using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// A compatible rebuild can move whole sections. Derive only the bindings
// used by the shared 101989 ABI. Installation separately requires WinVerifyTrust.
internal sealed partial class PhoenixLayout
{
    internal bool Portable { get; private set; }
    const long ImageBase = 0x140000000;
    const int ReferenceUI = 0x21f07000;
    int ui, end, textLength, initialized, dataRva, dataFile, dataSize, cfg, table, count;
    int UiShift { get { return ui - ReferenceUI; } }

    static int Int(byte[] b, int i) { return BitConverter.ToInt32(b, i); }
    static long Long(byte[] b, int i) { return BitConverter.ToInt64(b, i); }

    static byte[] ReadAt(Stream file, int pos, int size)
    {
        if (pos < 0 || pos > file.Length - size) throw new InvalidDataException();
        file.Position = pos;
        byte[] b = new byte[size];
        for (int i = 0; i < size;)
        {
            int n = file.Read(b, i, size - i);
            if (n == 0) throw new EndOfStreamException();
            i += n;
        }
        return b;
    }

    int Offset(long rva, int size)
    {
        if (rva < dataRva || rva - dataRva > dataSize - size) throw new InvalidDataException();
        return dataFile + (int)(rva - dataRva);
    }

    byte[] Data(Stream file, long rva, int size)
    {
        return ReadAt(file, Offset(rva, size), size);
    }

    bool CheckCopyTable(Stream file, int rva, int pos, int size)
    {
        int copy = locations[0x13c2d4f0];
        int index = Int(ReadAt(file, copy - Bias + 36, 4), 0);
        if (index < rva || index - rva > size - 64) return false;
        byte[] items = ReadAt(file, pos + (index - rva), 64);
        int[] relative = {46,276,104,159,282,255,240,112,269,213,198,80,227,176,136,48};
        for (int i = 0; i < 16; ++i)
            if (Int(items, 4 * i) != copy + relative[i]) return false;
        return true;
    }

    bool Sections(byte[] header, long length, SHA256 sha)
    {
        ui = Int(header, 0xc8);
        end = Int(header, 0x120);
        initialized = Int(header, 0x98);
        textLength = Int(header, 0x190);
        dataRva = Int(header, 0x1b4);
        dataFile = Int(header, 0x1bc);
        dataSize = Int(header, 0x1b8);
        if (ui <= 0 || ui > 0x40000000 || end <= 0 || end > 0x40000000 ||
            initialized <= 0 || initialized > end || Int(header, 0x94) != textLength ||
            Int(header, 0x124) <= 0 || (long)end + Int(header, 0x124) != length) return false;
        // Keep the architecture, section count, names, flags, alignment,
        // image base and load config format pinned. Only sizes and RVAs move.
        byte[] normalized = (byte[])header.Clone();
        foreach (int i in new[] {0x80,0x94,0x98,0xa0,0xc8,0xd0,0x108,0x110,0x118,0x11c,0x120,
                                 0x124,0x128,0x12c,0x130,0x148,0x150,0x160,0x164})
            Array.Clear(normalized, i, 4);
        long raw = TextStart, rva = TextRva;
        for (int i = 0x180; i < 0x310; i += 40)
        {
            int span = Int(header, i + 8), size = Int(header, i + 16);
            if (Int(header, i + 12) != rva || Int(header, i + 20) != raw ||
                span <= 0 || size <= 0 || (size & 511) != 0 ||
                (i != 0x1d0 && (size < span || size - span >= 512))) return false;
            raw += size;
            rva += ((long)Math.Max(size, span) + 4095) & ~4095L;
            Array.Clear(normalized, i + 8, 16);
        }
        int entry = Int(header, 0xa0);
        if (entry < TextRva || entry - TextRva >= Int(header, 0x188)) return false;
        // Normalization permits the directories to move, not to disappear or
        // point outside their owning section. This also applies without a fallback.
        foreach (int dir in new[] {0x108, 0x130, 0x148, 0x150, 0x160})
        {
            long start = Int(header, dir), span = Int(header, dir + 4);
            if (start < dataRva || span <= 0 || start + span > (long)dataRva + Int(header, 0x1b0))
                return false;
        }
        return raw == end && rva == ui && Int(header, 0x11c) % 12 == 0 &&
            MatchesSection(header, 0x118, 0x1f8) && MatchesSection(header, 0x110, 0x2c0) &&
            MatchesSection(header, 0x128, 0x2e8) && HexDigest(sha.ComputeHash(normalized)) ==
            "667107636f52d86a5528dddc2fc5792c0463675eda92bebaa77b320991f5a338";
    }

    static bool MatchesSection(byte[] header, int directory, int section)
    {
        return Int(header, directory) == Int(header, section + 12) &&
            Int(header, directory + 4) == Int(header, section + 8);
    }

    bool Imports(Stream file, byte[] header)
    {
        int first = Int(header, 0x160), length = Int(header, 0x164);
        if (length < 8 || length > 65536 || (length & 7) != 0) return false;
        byte[] slots = Data(file, first, length);
        int[] refs = {0x1aec68a8,0x1aec5b90,0x1aec5bc0,0x1aec5c20,0x1aec5e00,
                      0x1aec5e28,0x1aec5eb0,0x1aec5ef8,0x1aec64a0};
        string[] names = {"MessageBoxW","CloseHandle","CreateDirectoryW","CreateProcessW","GetEnvironmentVariableW",
                          "GetFileAttributesW","GetModuleHandleW","GetProcAddress","WaitForSingleObject"};
        for (int i = 0; i < length; i += 8)
        {
            long name = Long(slots, i);
            if (name <= 0) continue; // terminator or import by ordinal
            if (name > int.MaxValue) return false;
            string symbol = Encoding.ASCII.GetString(Data(file, name + 2, 32)).Split('\0')[0];
            int j = Array.IndexOf(names, symbol);
            if (j < 0) continue;
            if (locations.ContainsKey(refs[j])) return false;
            locations.Add(refs[j], first + i);
        }
        return Array.TrueForAll(refs, locations.ContainsKey);
    }

    bool Callbacks(Stream file, byte[] header)
    {
        int config = Offset(Int(header, 0x150), 0x140);
        byte[] load = ReadAt(file, config, 0x140);
        if (Int(load, 144) != 0x10500 || Long(load, 136) < 1 || Long(load, 136) > 2000000) return false;
        long cookie = Long(load, 88) - ImageBase;
        if (cookie < Int(header, 0x1dc) || cookie - Int(header, 0x1dc) > Int(header, 0x1e0) - 8) return false;
        locations.Add(0x20656200, (int)cookie);
        cfg = config + 128;
        count = (int)Long(load, 136);
        table = Offset(Long(load, 128) - ImageBase, count * 4);
        byte[] entries = ReadAt(file, table, count * 4);
        int last = 0;
        for (int i = 0; i < entries.Length; i += 4)
        {
            int target = Int(entries, i);
            if (target <= last || target >= dataRva) return false;
            last = target;
        }
        return true;
    }

    bool Categories(Stream file, SHA256 sha)
    {
        int categories = locations[0x14123728];
        byte[] bytes = Data(file, categories - 240, 240 + 6 * 64);
        for (int i = 240; i < bytes.Length; i += 64)
            foreach (int j in new[] {8,24,48})
                Buffer.BlockCopy(BitConverter.GetBytes(Long(bytes, i+j) - ImageBase - categories), 0, bytes, i+j, 8);
        if (HexDigest(sha.ComputeHash(bytes)) != "461065face912170757e9d4471ae262100998ff91a8f566a3a01f8266eee2f2e")
            return false;
        if (Encoding.ASCII.GetString(Data(file, locations[0x1a605a51], 13)) != "User Settings") return false;
        int field = locations[0x42b555c];
        byte[] lea = ReadAt(file, field - Bias + 0x69, 7);
        const string type = "mana_gpui::field_state::FieldState";
        return lea[0] == 0x4c && lea[1] == 0x8d && lea[2] == 5 &&
            Encoding.ASCII.GetString(Data(file, field + 0x70L + Int(lea, 3), type.Length)) == type;
    }

    bool Icons(Stream file, int start)
    {
        int[] indexes = {0,544,413,321,318,382,554,653,646,533,648};
        string[] names = {"A","Screen","MobilePhone","GlobeEarth","GameController","Link","Settings",
                          "TwitterNeutral","Transcript","RemoveReaction","Trash"};
        for (int i = 0; i < indexes.Length; i++)
        {
            long descriptor = Long(Data(file, start + indexes[i] * 80 + 16, 8), 0) - ImageBase;
            byte[] path = Data(file, descriptor + 24, 16);
            string expected = "icons/" + names[i] + ".svg";
            if (Long(path, 8) != expected.Length ||
                Encoding.ASCII.GetString(Data(file, Long(path, 0) - ImageBase, expected.Length)) != expected)
                return false;
        }
        return true;
    }

    bool Descriptors(Stream file, SHA256 sha)
    {
        // Match all three Rust source locations by path digest, length,
        // line and column. The scan is aligned, bounded and rejects duplicates.
        int[] refs = {0x14123920,0x1490c530,0x17f40e00};
        long[] source = {0x260000007a,0x28000006e7,0x0e00000517};
        string[] paths = {
            "3a59341eae50df47a64a49809891634b5c489597c54e39323084002bee93bab4",
            "f84856dda3e15eaec160364d341fc526b9f7e47b5598e95cb6b76c95a8fb8662",
            "09749a1dbf28ad3e73e812977d7e482d1e1207117ceba0d4bdfa504dc159c33f"
        };
        bool icons = false;
        const int block = 4 * 1024 * 1024;
        for (int offset = 0; offset < dataSize; offset += block)
        {
            byte[] b = ReadAt(file, dataFile + offset, Math.Min(block + 24, dataSize - offset));
            for (int i = 0; i < block && i + 24 <= b.Length; i += 8)
            {
                if (Long(b, i) == 0x40051eb840476c8b && Long(b, i+8) == 0x41b0000041a6fdf4)
                {
                    if (icons || !Icons(file, dataRva + offset + i - 48)) return false;
                    icons = true;
                }
                long length = Long(b, i + 8);
                int j = length == 141 ? 0 : length == 109 ? 1 : length == 99 ? 2 : -1;
                if (j < 0 || Long(b, i + 16) != source[j]) continue;
                if (HexDigest(sha.ComputeHash(Data(file, Long(b, i) - ImageBase, (int)length))) != paths[j])
                    continue;
                if (locations.ContainsKey(refs[j])) return false;
                locations.Add(refs[j], dataRva + offset + i);
            }
        }
        return icons && Array.TrueForAll(refs, locations.ContainsKey);
    }

    bool CheckPortable(Stream file, byte[] header, SHA256 sha)
    {
        try
        {
            return Sections(header, file.Length, sha) && Callbacks(file, header) && Imports(file, header) &&
                Categories(file, sha) && CheckCopyTable(file, dataRva, dataFile, dataSize) && Descriptors(file, sha);
        }
        catch (InvalidDataException) { return false; }
    }

    // Only invoked on a staged copy. Preserve the host's entire Guard CF
    // table and register the same aligned callback as the fixed writer.
    static void Section(BinaryWriter w, string name, int span, int rva, int size, int file, int flags)
    {
        w.Write(Encoding.ASCII.GetBytes(name.PadRight(8, '\0')));
        w.Write(span); w.Write(rva); w.Write(size); w.Write(file);
        w.Write(new byte[12]); w.Write(flags);
    }

    internal void WritePortable(FileStream file, byte[] code, int[] fixups, int callback, int reserve, int stateSize)
    {
        if (!Portable || !Compatible || code.Length > reserve || callback < 0 || callback >= code.Length ||
            (callback & 15) != 0) throw new InvalidDataException();
        for (int i = 0; i < fixups.Length; i += 3)
        {
            int pos = fixups[i], rva = fixups[i+1];
            if (LinksUnavailable && rva == unusedLinkTarget) continue;
            int shift = rva == 0 ? 0 : rva >= ReferenceUI ? UiShift : Delta(rva);
            int value = checked(Int(code, pos) + shift - fixups[i+2] * UiShift);
            Buffer.BlockCopy(BitConverter.GetBytes(value), 0, code, pos, 4);
        }
        byte[] entries = ReadAt(file, table, count * 4);
        int size = entries.Length + 4, extent = (size + 511) & ~511;
        int meta = ui + reserve + stateSize;
        file.SetLength(end);
        file.SetLength(end + code.Length + extent);
        using (var w = new BinaryWriter(file, Encoding.ASCII, true))
        {
            file.Position = 0x7e; w.Write((short)13);
            file.Position = 0x94; w.Write(textLength + code.Length); w.Write(initialized + extent); w.Write(512);
            file.Position = 0xc8; w.Write(meta + ((extent + 4095) & ~4095));
            file.Position = 0xd0; w.Write(0);
            file.Position = 0x120; w.Write(0L);
            file.Position = 0x310;
            Section(w, ".cplus", reserve, ui, code.Length, end, 0x60000020);
            Section(w, ".cpview", stateSize, ui + reserve, 0, 0, unchecked((int)0xc0000080));
            Section(w, ".cpmeta", size, meta, extent, end + code.Length, 0x40000040);
            file.Position = cfg; w.Write(ImageBase + meta); w.Write(count + 1L);
            file.Position = end; w.Write(code); w.Write(entries); w.Write(ui + callback);
        }
    }
}
