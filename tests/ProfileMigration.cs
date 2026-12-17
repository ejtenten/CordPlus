using System;
using System.IO;

// Two real client images on disk, no running Discord or network required.
internal static class ProfileMigration
{
    static void Main(string[] args)
    {
        string dir = Path.GetFullPath(Path.Combine("build", "migration-" + Guid.NewGuid().ToString("N")));
        string root = Path.Combine(dir, "Discord");
        string a = Path.Combine(root, "phoenix-" + Settings.Version);
        string b = Path.Combine(root, "phoenix-" + Settings101652.Version);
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
            next.Change(false, () => {});
            if (Phoenix.Hash(next.Client) != Settings101652.Original) throw new Exception("Restore failed");
            Console.WriteLine("OK  automatic 101321 to 101652, preferences, independent backups and restore");
        }
        finally
        {
            foreach (string folder in new[] {a, b})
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
