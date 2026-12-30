using System;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;
using System.Threading;

// Byte offsets match BadgeView in native/badges/presence.hpp. The two
// writers publish independent revisions and never own the same field.
internal static class BadgeView
{
    const int Owner = 0;
    const int Revision = 8;
    const int ReadOthers = 16;
    const int Serial = 24;
    const int Accepted = 32;
    const int Slot = 40;
    const int Count = 48;
    internal const int VersionState = 56;
    internal const int Refresh = 64;
    internal const int Editor = 72;
    internal const int Background = 76;
    const int Entries = 80;
    const int EntrySize = 24;
    internal const int Preview = Entries + EntrySize * BadgeProtocol.Limit;
    internal const int EditorClosed = Preview + 52;
    internal const int Community = Preview + 56;
    internal const int Library = Community + 4136 + 256 * 384;
    internal const int LibrarySlots = 2048, LibraryStride = 440;
    internal const int Feed = Library + 8 + LibrarySlots * LibraryStride;
    internal const int Bridge = Feed + 40 + 64 * 4136;
    internal const int Actions = Bridge + 32 + 256 * 32;
    internal const int Styles = Actions + 64 * 128;
    internal const int Commands = Styles + 32, CommandEntries = Commands + 32 + 4096;
    internal const int AccountFeed = CommandEntries + 1024 * 40;
    internal const int AccountSignals = AccountFeed + 4, AccountGeneration = AccountFeed + 8;
    internal const int Capacity = AccountFeed + 16;

    internal static bool IsCurrent(MemoryMappedViewAccessor view, long revision)
    {
        return view.ReadInt64(Revision) == revision;
    }

    internal static bool TryRead(
        MemoryMappedViewAccessor view, out long revision, out ulong id, out bool read)
    {
        id = 0;
        read = false;
        revision = view.ReadInt64(Revision);
        if ((revision & 1) != 0)
            return false;
        Thread.MemoryBarrier();
        id = view.ReadUInt64(Owner);
        read = view.ReadInt64(ReadOthers) == 1;
        Thread.MemoryBarrier();
        return IsCurrent(view, revision);
    }

    // Aligned single writer counters protect both directions against torn snapshots.
    internal static bool Publish(
        MemoryMappedViewAccessor view, long revision, long slot, List<BadgeProtocol.Entry> list)
    {
        if (list.Count > BadgeProtocol.Limit || !IsCurrent(view, revision))
            return false;
        long serial = view.ReadInt64(Serial) & ~1L;
        view.Write(Serial, serial + 1);
        Thread.MemoryBarrier();
        view.Write(Accepted, revision);
        view.Write(Slot, slot);
        view.Write(Count, (long)list.Count);
        int offset = Entries;
        foreach (var item in list)
        {
            view.Write(offset, item.Prefix);
            view.Write(offset + 8, item.Suffix);
            view.Write(offset + 16, item.Until);
            offset += EntrySize;
        }
        Thread.MemoryBarrier();
        view.Write(Serial, serial + 2);
        return true;
    }
}
