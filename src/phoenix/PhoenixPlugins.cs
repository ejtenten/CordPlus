using System;
using System.Collections.Generic;
using System.IO;

internal sealed partial class PhoenixLayout
{
    internal string DisabledPlugin { get; private set; }
    readonly HashSet<int> omitted = new HashSet<int>();

    // Audited entry points of the 101989 family only. Presence, DirectRow,
    // member rows and the account panel are also used by badges. Never skip
    // those, shared dependencies, or anything unknown to this list.
    static string Owner(string name)
    {
        switch (name)
        {
            case "ChatTime": case "AlternateChatTime": case "ProfileRow":
                return "platform_indicators";
            case "CachedEdit": case "ReplaceEdit": case "SharedEdit": case "EditedBody":
                return "edit_history";
            case "CachedDeletion": case "DeletedEvents": case "DeletedStyle": case "DeletedText":
            case "AlternateMedia": case "MessageReactions": case "MessageActions": case "TrashLabel":
            case "PopupReactions": case "MenuReactions": case "SelectionMenu": case "MessageMenu":
            case "MessageClick": case "MessageCommand":
                return "message_logger";
            case "ReplyDefault": return "no_reply_mention";
            case "Typing": return "silent_typing";
            case "MessageCalendar": case "MessageClock": return "better_timestamps";
            case "ViewerWheel": case "ImageZoomLimit": return "image_zoom";
            case "BackgroundScene": case "BackgroundQuads": case "PaintBackground":
                return "image_background";
            default: return null;
        }
    }

    bool IsolateMissingSites()
    {
        if (!Latest || Ambiguous != 0) return false;
        string plugin = null;
        foreach (var point in points)
        {
            if (point.Hits != 0) continue;
            // These two frame guards only validate the stack for ChatTime
            // and AlternateChatTime. Neither is an address used by the writer.
            string owner = point.Kind == "site" ? Owner(point.Name) :
                point.Kind == "host" && (point.Name == "ChatFrame" || point.Name == "AlternateFrame")
                    ? "platform_indicators" : null;
            if (owner == null || (plugin != null && plugin != owner))
                return false;
            plugin = owner;
        }
        if (plugin == null) return false;
        // Leave every original site of this plugin intact, even ones that
        // matched. Keep checking all resolved destinations and overlaps.
        foreach (var point in points)
            if (point.Kind == "site" && Owner(point.Name) == plugin) omitted.Add(point.Rva);
        DisabledPlugin = plugin;
        return true;
    }

    internal void ApplyAvailability(byte[] code, int offset, string[] catalog)
    {
        if (!Compatible || !Latest || offset < 0 || offset >= code.Length || code[offset] != 0)
            throw new InvalidDataException("Invalid Phoenix plugin state.");
        if (DisabledPlugin == null) return;
        int index = Array.IndexOf(catalog, DisabledPlugin);
        if (index < 0 || index >= 64) throw new InvalidDataException("Unknown Phoenix plugin.");
        code[offset] = (byte)(index + 1);
    }
}
