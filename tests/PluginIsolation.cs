using System;
using System.IO;
using System.Linq;

// Only scratch files in build/. No launcher, installation or execution.
internal sealed partial class PhoenixLayout
{
    static int Position(Point point) { return point.Found - Bias; }

    static void CheckPlugin(string source, string temp, PhoenixLayout stock, string plugin,
        string sites, int index, params string[] changes)
    {
        var expected = sites.Split(' ');
        var all = stock.points.Where(p => p.Kind == "site").ToArray();
        File.Copy(source, temp, true);
        using (var file = File.Open(temp, FileMode.Open, FileAccess.ReadWrite))
        {
            foreach (string change in changes)
            {
                var p = stock.points.First(point => point.Name == change);
                // Change only the part outside the overlapping return guard.
                int pos = Position(p) - (change == "ReplyDefault" ? p.Left : 0);
                int value = ReadAt(file, pos, 1)[0];
                file.Position = pos;
                file.WriteByte((byte)(value ^ 1));
            }
        }
        var layout = Read(temp);
        if (layout == null || layout.Compatible != (plugin != null))
            throw new Exception("Wrong compatibility: " + string.Join(", ", changes));
        if (plugin == null)
        {
            Console.WriteLine("OK  refused " + string.Join(", ", changes));
            return;
        }
        if (layout.DisabledPlugin != plugin || DiscordPublisher.Verified(temp))
            throw new Exception("Unexpected isolation or publisher result: " + plugin);

        using (var file = File.Open(temp, FileMode.Open, FileAccess.ReadWrite))
        {
            var before = all.Select(p => ReadAt(file, Position(p), 5)).ToArray();
            Settings101989.WriteMapped(file, layout);
            for (int i = 0; i < all.Length; ++i)
            {
                bool untouched = ReadAt(file, Position(all[i]), 5).SequenceEqual(before[i]);
                if (untouched != expected.Contains(all[i].Name))
                    throw new Exception(plugin + " unexpected write set: " + all[i].Name);
            }
            int code = Int(ReadAt(file, 0x310, 40), 20);
            if (ReadAt(file, code + Settings101989.AvailabilityOffset, 1)[0] != index)
                throw new Exception("Incorrect plugin index for " + plugin);
        }
        Console.WriteLine("OK  " + plugin + " isolated, checked all " + all.Length + " sites");
    }

    static void Main(string[] args)
    {
        foreach (var source in args)
        {
            if (Phoenix.Hash(source) != Settings101989.Original && Phoenix.Hash(source) != Settings102170.Original)
                throw new InvalidDataException("Expected 101989 or 102170");
            string temp = Path.Combine("build", Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                var stock = Read(source);
                if (!stock.Compatible || stock.DisabledPlugin != null || stock.Matched != 62)
                    throw new Exception("Bad stock profile");
                Console.WriteLine("Checking " + Path.GetFileName(source));
                CheckPlugin(source, temp, stock, "message_logger",
                    "CachedDeletion DeletedEvents DeletedStyle DeletedText AlternateMedia MessageReactions " +
                    "MessageActions TrashLabel PopupReactions MenuReactions SelectionMenu MessageMenu MessageClick MessageCommand",
                    1, "CachedDeletion");
                CheckPlugin(source, temp, stock, "edit_history", "CachedEdit ReplaceEdit SharedEdit EditedBody",
                    2, "CachedEdit", "SharedEdit");
                CheckPlugin(source, temp, stock, "platform_indicators", "ChatTime AlternateChatTime ProfileRow",
                    3, "ProfileRow");
                CheckPlugin(source, temp, stock, "platform_indicators", "ChatTime AlternateChatTime ProfileRow",
                    3, "ChatFrame");
                CheckPlugin(source, temp, stock, "image_background", "BackgroundScene BackgroundQuads PaintBackground",
                    4, "PaintBackground");
                CheckPlugin(source, temp, stock, "silent_typing", "Typing", 5, "Typing");
                CheckPlugin(source, temp, stock, "no_reply_mention", "ReplyDefault", 6, "ReplyDefault");
                CheckPlugin(source, temp, stock, "image_zoom", "ViewerWheel ImageZoomLimit", 7, "ImageZoomLimit");
                CheckPlugin(source, temp, stock, "better_timestamps", "MessageCalendar MessageClock", 8, "MessageClock");
                CheckPlugin(source, temp, stock, null, "", 0, "Typing", "MessageClock");
                CheckPlugin(source, temp, stock, null, "", 0, "Typing", "FrameWithPrompt");
                CheckPlugin(source, temp, stock, null, "", 0, "DirectRow");
            }
            finally { File.Delete(temp); }
        }
    }
}
