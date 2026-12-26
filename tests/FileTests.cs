using System;
using System.IO;

internal static class FileTests
{
    static void Check(bool success, string message)
    {
        if (!success)
            throw new Exception(message);
        Console.WriteLine("OK  " + message);
    }

    static void Fails(Action action, string message)
    {
        try
        {
            action();
        }
        catch (IOException)
        {
            Check(true, message);
            return;
        }
        throw new Exception(message);
    }

    static int ReadInt(FileStream file, int pos)
    {
        var buffer = new byte[4];
        file.Position = pos;
        if (file.Read(buffer, 0, 4) != 4) throw new EndOfStreamException();
        return BitConverter.ToInt32(buffer, 0);
    }

    static void CheckLayout(string stock, string copy)
    {
        var reference = PhoenixLayout.Read(stock);
        Check(reference.Compatible && reference.Matched == 62 && reference.ResolvedHosts == 133,
            "All UI sites, dependencies and branch targets match the reference");
        using (var file = File.OpenRead(stock))
            Check(Phoenix.ExpectedImage(file, reference) == Settings.CordPlus,
                "Resolved installer matches the pinned image byte for byte");

        CheckRelocation(stock, copy, false);
    }

    static void CheckRelocation(string stock, string copy, bool modern, bool latest = false)
    {
        // FrameWithPrompt in an inert scratch copy. Place each profile's
        // eight-byte search key across the 4 MiB read boundary.
        int old = (latest ? 0x203395 : modern ? 0x98547 : 0x231839) - 0xc00;
        int moved = 0x400400 - 4 - (modern ? 25 : 64) + 32;
        int delta = moved - old;
        int start = (latest ? 0x21f07000 : modern ? 0x1fe42000 : 0x1df38000) - 0xc00;
        var block = new byte[latest ? 545 : 112];
        using (var file = File.Open(copy, FileMode.Open, FileAccess.ReadWrite))
        {
            file.Position = old - 32;
            if (file.Read(block, 0, block.Length) != block.Length) throw new EndOfStreamException();
            Buffer.BlockCopy(BitConverter.GetBytes(BitConverter.ToInt32(block, 33) - delta), 0, block, 33, 4);
            file.Position = moved - 32;
            file.Write(block, 0, block.Length);
        }
        var duplicate = PhoenixLayout.Read(copy);
        Check(!duplicate.Compatible && duplicate.Ambiguous == 1, "Duplicate instruction window rejected");
        using (var file = File.OpenWrite(copy))
        {
            file.Position = old;
            file.WriteByte(0);
            file.Position = moved + 1;
            file.WriteByte((byte)(block[33] ^ 1));
        }
        var wrongTarget = PhoenixLayout.Read(copy);
        Check(!wrongTarget.Compatible && wrongTarget.Matched == wrongTarget.Sites,
            "An incorrect call destination fails even with every window matched");
        using (var file = File.OpenWrite(copy))
        {
            file.Position = moved + 1;
            file.WriteByte(block[33]);
            if (latest)
            {
                // A new LLD build ID and timestamp, with the same data layout.
                foreach (long offset in new long[] {0x80, 0x1adf465c, 0x1adf4678, 0x1adf4694})
                {
                    file.Position = offset;
                    file.WriteByte(0x5a);
                }
            }
        }
        var relocated = PhoenixLayout.Read(copy);
        Check(relocated.Compatible && !DiscordPublisher.Verified(copy),
            "Moved call resolved, but modified unsigned input cannot qualify as a Discord release");
        using (var file = File.Open(copy, FileMode.Open, FileAccess.ReadWrite))
        {
            Check(relocated.Modern == modern && relocated.Latest == latest, "Correct profile after relocation");
            if (latest) Settings101989.WriteMapped(file, relocated);
            else if (modern) Settings101652.WriteMapped(file, relocated);
            else Settings.WriteMapped(file, relocated);
            int target = moved + 5 + ReadInt(file, moved + 1);
            Check((ReadInt(file, old) & 255) == 0 && (ReadInt(file, moved) & 255) == 0xe8 &&
                  target >= start && target < start + 0x14000,
                "The relocated call points inside CordPlus and the old location is untouched");
        }
        File.Copy(stock, copy, true);
    }

    static void CheckCurrent(string stock, string python, string root, string legacy)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "phoenix-" + Settings101652.Version)).FullName;
        var client = new Phoenix(root);
        try
        {
            string path = Path.Combine(folder, "Discord.exe");
            File.Copy(stock, path);
            client = new Phoenix(root);
            Check(client.Inspect() == Settings101652.Original && client.Profile.CordPlus == Settings101652.CordPlus,
                "101652 selected over the older profile");
            var layout = PhoenixLayout.Read(path);
            Check(layout.Modern && layout.Compatible && layout.Matched == layout.Sites &&
                  layout.ResolvedHosts == layout.Hosts, "101652 code, data and callers verified");
            using (var file = File.OpenRead(path))
                Check(Phoenix.ExpectedImage(file, layout) == Settings101652.CordPlus, "101652 mapped image matches");
            CheckRelocation(stock, path, true);
            client.Change(true, () => {});
            Check(new Phoenix(root).Installed() && Phoenix.Hash(client.Original) == Settings101652.Original,
                "101652 install and backup");
            using (var test = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                python, "tests\\current_test.py \"" + path + "\"") { UseShellExecute = false }))
            {
                test.WaitForExit();
                Check(test.ExitCode == 0, "101652 native plugin tests");
            }
            client.Change(true, () => {}, true);
            client.Change(false, () => {});
            Check(Phoenix.Hash(path) == Settings101652.Original && !File.Exists(client.Original) &&
                Phoenix.Hash(legacy) == Settings.Original, "101652 restored without touching 101321");
        }
        finally
        {
            File.Delete(Path.Combine(folder, "Discord.exe.cordplus-original"));
            File.Delete(Path.Combine(folder, "Discord.exe"));
            Directory.Delete(folder);
        }
    }

    static void Main(string[] args)
    {
        // Only tmp directories created by this test are ever changed.
        string container = Path.GetFullPath(Path.Combine("build", "fixture-" + Guid.NewGuid().ToString("N")));
        string path = Path.Combine(container, "Discord");
        string folder = Directory.CreateDirectory(Path.Combine(path, "phoenix-" + Settings.Version)).FullName;
        File.WriteAllText(Path.Combine(folder, "Discord.exe"), "wrong file");
        var client = new Phoenix(path);
        string config = Path.Combine(path, "launcher_settings.toml");
        int closes = 0;
        Action close = () => ++closes;
        try
        {
            File.WriteAllText(client.Launcher, "test");
            File.WriteAllText(config, "distribution = \"electron\"\r\n");
            Fails(() => client.Change(true, close), "classic distribution rejected");
            File.WriteAllText(config, "distribution = \"phoenix\"\r\n");
            Fails(() => client.Change(true, close), "wrong hash rejected");
            File.Copy(args[0], client.Client, true);
            CheckLayout(args[0], client.Client);
            string newer = Directory.CreateDirectory(Path.Combine(path, "phoenix-2.0.999999")).FullName;
            string future = Path.Combine(newer, "Discord.exe");
            File.WriteAllText(future, "future");
            Fails(() => client.Change(true, close), "setup pinned to an older folder stops after an update");
            var fresh = new Phoenix(path);
            Check(fresh.Client == future, "reopened setup selects the newer complete folder");
            Fails(() => fresh.Change(true, close), "unrecognized new executable left alone");
            File.Delete(future);
            Directory.Delete(newer);
            Check(closes == 0, "preflight errors do not close Discord");
            Fails(() => client.Change(true,
                      () =>
                      { throw new IOException("cancelled"); }),
                "abort before replace");
            Check(!client.Installed() && !File.Exists(client.Original) &&
                      Directory.GetFiles(Path.GetDirectoryName(client.Client), "*.tmp").Length == 0,
                "clean abort");
            client.Change(true, close);
            Check(new Phoenix(path).Installed(), "new instance sees installation and verified backup");
            client.Change(true, close);
            Check(closes == 1, "idempotent install");
            client.PrepareRemoval();
            client.PrepareRemoval();
            Check(Phoenix.Hash(client.Removal) == Phoenix.Hash(@"build\Uninstall.exe"),
                "standalone uninstaller deployed");
            string ini = Path.Combine(client.Data, "settings.ini");
            string preferences = "[Plugins]\r\nSilentTyping=1\r\n";
            File.WriteAllText(ini, preferences);
            File.WriteAllText(client.BackgroundFile, "local test background");
            DateTime old = DateTime.UtcNow.AddDays(-1);
            File.SetLastWriteTimeUtc(client.Client, old);
            client.Change(true, close, reinstall: true);
            client.PrepareRemoval();
            Check(closes == 2 && File.GetLastWriteTimeUtc(client.Client) > old && client.Installed(),
                "reinstall rebuilds an already current client");
            Check(Phoenix.Hash(client.Original) == Settings.Original && File.ReadAllText(ini) == preferences,
                "reinstall preserves the original and plugin preferences");
            if (args.Length > 1)
            {
                var test = new System.Diagnostics.ProcessStartInfo(
                    args[1], "tests\\verify_ui.py \"" + client.Client + "\"") { UseShellExecute = false };
                using (var child = System.Diagnostics.Process.Start(test))
                {
                    child.WaitForExit();
                    Check(child.ExitCode == 0, "compiled GPUI navigation tests");
                }
            }
            using (var f = File.OpenWrite(client.Original)) f.WriteByte(0);
            Fails(() => client.Change(true, close, reinstall: true), "reinstall rejects damaged backup");
            Fails(() => client.Change(false, close), "corrupted backup rejected");
            File.Copy(args[0], client.Original, true);
            client.Change(false, close);
            Check(!client.Installed() && !File.Exists(client.Original) && closes == 3, "byte-exact restore");
            Check(File.ReadAllText(client.BackgroundFile) == "local test background", "background preserved");
            client.CleanRemoval();
            Check(!Directory.Exists(client.Data), "CordPlus files removed");
            Check(Phoenix.Hash(args[0]) == Settings.Original, "source installation intact");
            if (args.Length > 3)
            {
                var layout = PhoenixLayout.Read(args[3]);
                Check(layout.Latest && layout.Compatible && layout.Matched == layout.Sites &&
                    layout.ResolvedHosts == layout.Hosts, "101989 unique code and data references");
                using (var file = File.OpenRead(args[3]))
                    Check(Phoenix.ExpectedImage(file, layout) == Settings101989.CordPlus, "101989 mapped image matches");
                string scratch = Path.Combine(path, "relocation.tmp");
                try
                {
                    File.Copy(args[3], scratch);
                    CheckRelocation(args[3], scratch, true, true);
                    using (var file = File.OpenWrite(scratch))
                    {
                        file.Position = 0x1adf4690; // RSDS marker, outside the permitted build ID
                        file.WriteByte(0);
                    }
                    Check(!PhoenixLayout.Read(scratch).Compatible, "101989 unrelated data change rejected");
                }
                finally { File.Delete(scratch); }
            }
            if (args.Length > 4)
            {
                var layout = PhoenixLayout.Read(args[4]);
                Check(layout.Portable && layout.Compatible && layout.Matched == layout.Sites &&
                    layout.ResolvedHosts == layout.Hosts, "102170 identified by the 101989 map");
                using (var file = File.OpenRead(args[4]))
                    Check(Phoenix.ExpectedImage(file, layout) == Settings102170.CordPlus,
                        "Portable migration matches independently linked 102170 image byte for byte");
            }
            if (args.Length > 2) CheckCurrent(args[2], args[1], path, client.Client);
        }
        finally
        {
            // Only our named test files, no recursive removal.
            File.Delete(client.Original);
            File.Delete(client.Client);
            File.Delete(config);
            File.Delete(client.Launcher);
            Directory.Delete(Path.GetDirectoryName(client.Client));
            Directory.Delete(path);
            client.CleanRemoval();
            Directory.Delete(container);
        }
    }
}
