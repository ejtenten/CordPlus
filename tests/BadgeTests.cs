using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

internal static class BadgeTests
{
    static void Check(bool success, string message)
    {
        if (!success)
            throw new Exception(message);
    }

    static void CheckSnapshots()
    {
        // Deliberately use the ABI byte positions, independent of production constants.
        Check(BadgeView.Preview == 80 + 24 * 4096 && BadgeView.Capacity == BadgeView.Preview + 56,
            "Shared mapping capacity");
        using (var file = MemoryMappedFile.CreateNew(null, BadgeView.Capacity))
        using (var view = file.CreateViewAccessor())
        {
            long revision;
            ulong owner;
            bool show;
            view.Write(0, 123UL);
            view.Write(8, 1L);
            view.Write(16, 1L);
            Check(!BadgeView.TryRead(view, out revision, out owner, out show), "Read unfinished revision");
            view.Write(8, 2L);
            Check(BadgeView.TryRead(view, out revision, out owner, out show) && revision == 2 &&
                      owner == 123 && show,
                "Stable snapshot");
            var list = new List<BadgeProtocol.Entry>(new BadgeProtocol.Entry[4096]);
            Check(BadgeView.Publish(view, revision, 10, list), "Full list rejected");
            list.Add(new BadgeProtocol.Entry());
            Check(!BadgeView.Publish(view, revision, 10, list), "Oversized list accepted");
            Check(view.ReadInt64(24) == 2 && view.ReadInt64(48) == 4096, "Rejected write changed snapshot");
        }
    }

    internal static void Run()
    {
        CheckSnapshots();
        const ulong id = 123456789123456789;
        string digest = BadgeProtocol.Digest(id, 12345);
        Check(digest == "40a0909bf887951238fe86de8fc758ca", "Badge format");
        Check(BadgeProtocol.Digest(id, 12346) != digest, "Hash rotation");
        string response = "ok\n12345 " + digest + " 90\n12344 " + new string('0', 32) + " 1";
        var entries = BadgeProtocol.Parse(response, 12345, 99);
        Check(entries.Count == 2 && entries[0].Until == 1099 && entries[1].Until == 90099, "Expiry");
        foreach (var bad in new[] { "", "ok\n0 abc 90", response + "00", "ok\n12343 " + digest + " 5" })
        {
            bool refused = false;
            try
            {
                BadgeProtocol.Parse(bad, 12345, 0);
            }
            catch (InvalidDataException)
            {
                refused = true;
            }
            Check(refused, "Bad response accepted");
        }

        using (var file = MemoryMappedFile.CreateNew(null, BadgeView.Capacity))
        using (var view = file.CreateViewAccessor())
        {
            view.Write(0, id);
            view.Write(8, 2L);
            view.Write(16, 1L);
            Check(!BadgeView.Publish(view, 1, 12345, entries), "Late response accepted");
            Check(BadgeView.Publish(view, 2, 12345, entries) && view.ReadInt64(48) == 2 &&
                      view.ReadInt64(120) == 90099,
                "Shared view layout");
            var log = new List<string>();
            int step = 0;
            Badges.Worker(view,
                () =>
                {
                    if (++step == 3)
                    {
                        view.Write(8, 4L);
                        view.Write(16, 0L);
                    }
                    if (step == 4)
                    {
                        view.Write(8, 6L);
                        view.Write(0, 0L);
                    }
                    if (step == 6)
                    {
                        view.Write(8, 8L);
                        view.Write(0, id + 1);
                        view.Write(16, 1L);
                    }
                    return step <= 7;
                },
                body =>
                {
                    string[] fields = body.Split(' ');
                    Check(!body.Contains(id.ToString()) && fields.Length == 4, "Unexpected network data");
                    log.Add(fields[0]);
                    if (fields[0] != "view")
                        return "ok";
                    return "ok\n" + fields[2] + " " + fields[3] + " 90";
                });
            Check(string.Join(",", log) == "view,share,leave,view,leave", "Worker lifecycle");
            Check(view.ReadInt64(32) == 8 && view.ReadInt64(48) == 1, "New owner");
        }
        CheckUpdateStates();
        Console.WriteLine(
            "OK  badge rotation, TTL, viewer choice, withdrawal, account switch and update states");
    }

    static void CheckUpdateStates()
    {
        var release = "{\"version\":\"0.4.3\",\"platform\":\"windows\",\"architecture\":\"x64\"," +
                      "\"discordPhoenix\":\"" + Settings.Version +
                      "\",\"downloadUrl\":\"/downloads/CordPlus-0_4_3.exe\"," +
                      "\"size\":1000000,\"sha256\":\"" + new string('a', 64) + "\"}";
        byte[] bytes = Encoding.ASCII.GetBytes(release);
        string label;
        Check(UpdateMonitor.ReleaseState(bytes, Updates.Parse("0.4.2"), out label) == 2 && label == "0.4.3",
            "Newer");
        Check(UpdateMonitor.ReleaseState(bytes, Updates.Parse("0.4.3"), out label) == 1 && label == null,
            "Current");
        Check(UpdateMonitor.ReleaseState(new byte[0], Updates.Parse("0.4.3"), out label) == 3, "Unavailable");
        var older = Updates.Parse("0.4.2");
        var same = Updates.Parse("0.4.3");
        var newer = Updates.Parse("0.4.4");
        for (int build = 200000; build < 200100; ++build)
        {
            string phoenix = "2.0." + build;
            Check(UpdateMonitor.ReleaseState(bytes, newer, out label, phoenix) == 1 && label == null,
                "Local release ahead of server");
            Check(UpdateMonitor.ReleaseState(bytes, same, out label, phoenix) == 1 && label == null,
                "Same release after Phoenix update");
            Check(UpdateMonitor.ReleaseState(bytes, older, out label, phoenix) == 4 && label == null,
                "Manual link only for unlisted Phoenix");
            Check(Updates.Newer(bytes, older, phoenix) == null, "No automatic notice for unlisted Phoenix");
        }
        Check(UpdateMonitor.ReleaseState(bytes, older, out label, "2.0.200000", Settings.Version) == 2 &&
              label == "0.4.3", "Verified reference enables automatic notice");
        var listed = Encoding.ASCII.GetBytes(release.Insert(1, "\"discordPhoenixVersions\":[\"2.0.102170\"],"));
        Check(UpdateMonitor.ReleaseState(listed, older, out label, "2.0.102170") == 2, "Additional profile");
        foreach (var bad in new[] { release.Replace("windows", "linux"), release.Replace("x64", "arm64"),
                  release.Replace("0_4_3", "0_4_9"), release.Replace(new string('a', 64), "wrong") })
            Check(UpdateMonitor.ReleaseState(Encoding.ASCII.GetBytes(bad), newer, out label, "2.0.200000") == 3,
                "Invalid metadata must not report up to date");
        Console.WriteLine("OK  100 unlisted Phoenix versions, older, equal and newer CordPlus feeds");
    }
}
