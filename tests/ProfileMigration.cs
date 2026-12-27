using System;
using System.IO;

// Compiled only into this test process. Remove every pinned hash for 102170
// so the real publisher, discovery, staging and restore paths have to run.
internal sealed partial class Phoenix
{
    internal static void HideStableProfile()
    {
        int index = Array.FindIndex(Bundled, p => p.Original == Settings102170.Original);
        if (index <= 0) throw new Exception("Missing stable test profile");
        Bundled[index] = Bundled[0];
        if (Array.Exists(Bundled, p => p.Recognizes(Settings102170.Original) || p.Recognizes(Settings102170.CordPlus)))
            throw new Exception("102170 still pinned");
    }
}

// Four real client images on disk, no running Discord or network required.
internal static class ProfileMigration
{
    static void Main(string[] args)
    {
        string dir = Path.GetFullPath(Path.Combine("build", "migration-" + Guid.NewGuid().ToString("N")));
        string root = Path.Combine(dir, "Discord");
        string a = Path.Combine(root, "phoenix-" + Settings.Version);
        string b = Path.Combine(root, "phoenix-" + Settings101652.Version);
        string c = Path.Combine(root, "phoenix-" + Settings101989.Version);
        string d = Path.Combine(root, "phoenix-" + Settings102170.Version);
        string unknown = Path.Combine(root, "phoenix-2.0.999999");
        Directory.CreateDirectory(a);
        string config = Path.Combine(root, "launcher_settings.toml");
        string launcher = Path.Combine(root, "Discord.exe");
        string prefs = Path.Combine(dir, "CordPlus", "settings.ini");
        try
        {
            File.WriteAllText(launcher, "fixture");
            File.WriteAllText(config, "distribution = \"phoenix\"");
            File.Copy(args[0], Path.Combine(a, "Discord.exe"));
            var old = new Phoenix(root);
            old.Change(true, () => {});
            Directory.CreateDirectory(old.Data);
            const string text = "[Plugins]\r\nimage_zoom=1\r\n";
            File.WriteAllText(prefs, text);
            Directory.CreateDirectory(b);
            File.Copy(args[1], Path.Combine(b, "Discord.exe"));
            if (!old.KeepOnNewBuild()) throw new Exception("No transition");
            var next = old.Refresh();
            if (!next.Installed() || next.Profile.CordPlus != Settings101652.CordPlus || File.ReadAllText(prefs) != text ||
                Phoenix.Hash(old.Original) != Settings.Original || Phoenix.Hash(next.Original) != Settings101652.Original)
                throw new Exception("Incorrect migration or backup");
            Directory.CreateDirectory(c);
            File.Copy(args[2], Path.Combine(c, "Discord.exe"));
            if (!next.KeepOnNewBuild()) throw new Exception("No transition to 101989");
            var latest = next.Refresh();
            if (!latest.Installed() || latest.VerifiedReference != Settings101989.Version ||
                Phoenix.Hash(latest.Original) != Settings101989.Original || File.ReadAllText(prefs) != text)
                throw new Exception("Incorrect migration to 101989");
            if (Array.IndexOf(args, "--discover") >= 0)
            {
                Phoenix.HideStableProfile();
                Console.WriteLine("Testing a signed 102170 update without the pinned profile");
            }
            Directory.CreateDirectory(d);
            File.Copy(args[3], Path.Combine(d, "Discord.exe"));
            if (!latest.KeepOnNewBuild()) throw new Exception("No transition to 102170");
            var stable = latest.Refresh();
            if (!stable.Installed() || stable.VerifiedReference != Settings102170.Version ||
                stable.Profile.CordPlus != Settings102170.CordPlus ||
                Phoenix.Hash(stable.Original) != Settings102170.Original || File.ReadAllText(prefs) != text)
                throw new Exception("Incorrect migration to 102170");
            Directory.CreateDirectory(unknown);
            string future = Path.Combine(unknown, "Discord.exe");
            File.WriteAllText(future, "unknown");
            int closed = 0;
            var afterUpdate = latest.Refresh();
            afterUpdate.RestoreInstallations(item => { ++closed; });
            if (closed != 4 || Phoenix.Hash(stable.Client) != Settings102170.Original || Phoenix.Hash(old.Client) != Settings.Original ||
                Phoenix.Hash(latest.Client) != Settings101989.Original || File.ReadAllText(future) != "unknown" ||
                File.ReadAllText(prefs) != text || afterUpdate.FindInstallations().Count != 0)
                throw new Exception("Restore across launcher update failed");
            if (Phoenix.Hash(next.Client) != Settings101652.Original) throw new Exception("Restore failed");
            Console.WriteLine("OK  automatic 101321 to 101652 to 101989 to 102170, preferences, independent backups and restore");
        }
        finally
        {
            foreach (string folder in new[] {a, b, c, d, unknown})
            {
                if (!Directory.Exists(folder)) continue;
                File.Delete(Path.Combine(folder, "Discord.exe"));
                File.Delete(Path.Combine(folder, "Discord.exe.cordplus-original"));
                Directory.Delete(folder);
            }
            File.Delete(prefs);
            File.Delete(config);
            File.Delete(launcher);
            Directory.Delete(root);
            if (Directory.Exists(Path.GetDirectoryName(prefs))) Directory.Delete(Path.GetDirectoryName(prefs));
            Directory.Delete(dir);
        }
    }
}
