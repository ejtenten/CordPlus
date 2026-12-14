using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

internal sealed partial class Phoenix
{
    internal static readonly Version VersionNumber = typeof(Phoenix).Assembly.GetName().Version;
    internal static string Label(Version v)
    {
        return v.Revision == 0 ? v.ToString(3) : v.ToString();
    }
    internal static string Display(Version v)
    {
        return v.Build == 0 && v.Revision == 0 ? v.ToString(2) : Label(v);
    }

    internal readonly string Root, Client, Launcher, Original, Data, Removal;
    internal const string Build = "phoenix-" + Settings.Version;
    // Keep the installed image hashes of released builds for in-place upgrades.
    internal static readonly string[] Releases = ReleaseHistory.Hashes;

    internal const string InstallerMutex = @"Local\CordPlus-Settings-Installer";

    internal static Phoenix CurrentUser()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new Phoenix(Path.Combine(local, "Discord"));
    }

    internal Phoenix(string root)
    {
        Root = Path.GetFullPath(root);
        Launcher = Path.Combine(Root, "Discord.exe");
        Client = Path.Combine(Root, Build, "Discord.exe");
        Original = Client + ".cordplus-original";
        Data = Path.Combine(Path.GetDirectoryName(Root), "CordPlus");
        Removal = Path.Combine(Data, "Uninstall.exe");
    }

    internal static string Hash(Stream stream)
    {
        stream.Position = 0;
        using (var sha = new SHA256Cng())
        {
            var buffer = new byte[1024 * 1024];
            int n;
            while ((n = stream.Read(buffer, 0, buffer.Length)) != 0)
                sha.TransformBlock(buffer, 0, n, null, 0);
            sha.TransformFinalBlock(buffer, 0, 0);
            return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
        }
    }

    internal static string Hash(string path)
    {
        using (var stream = File.OpenRead(path)) return Hash(stream);
    }

    internal static void Regular(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("This path contains an unsupported link. " + path);
    }

    private void CheckVersion()
    {
        if (!File.Exists(Launcher) || !File.Exists(Client))
            throw new IOException(
                "Install Discord Phoenix " + Settings.Version + " (x64) in " + Root + " to continue.");
        Regular(Root);
        Regular(Launcher);
        Regular(Path.GetDirectoryName(Client));
        Regular(Client);
        var target = new Version(Settings.Version);
        foreach (string dir in Directory.GetDirectories(Root, "phoenix-*"))
        {
            Version v;
            if (Version.TryParse(Path.GetFileName(dir).Substring(8), out v) && v > target &&
                File.Exists(Path.Combine(dir, "Discord.exe")))
                throw new IOException(
                    "Phoenix " + v + " is newer than the supported version (" + Settings.Version + ").");
        }
        string config = Path.Combine(Root, "launcher_settings.toml");
        if (!File.Exists(config) ||
            !Regex.IsMatch(File.ReadAllText(config), @"(?m)^\s*distribution\s*=\s*""phoenix""\s*(?:#.*)?$"))
            throw new IOException(
                "Enable Phoenix in Discord settings and open Discord once before installing CordPlus.");
    }

    internal string Inspect()
    {
        CheckVersion();
        string current = Hash(Client);
        if (current != Settings.Original && current != Settings.CordPlus &&
            Array.IndexOf(Releases, current) < 0)
            throw new IOException(
                "The Discord file does not match a supported build. No files were changed.");
        if (File.Exists(Original))
        {
            Regular(Original);
            if (Hash(Original) != Settings.Original)
                throw new IOException(
                    "The original backup failed verification. Repair Discord and try again.");
        }
        else if (current != Settings.Original)
            throw new IOException("The original backup is missing. Run the Discord installer to restore it.");
        return current;
    }

    internal bool Installed()
    {
        return Inspect() == Settings.CordPlus;
    }

    // Prepare everything first, before asking the desktop client to exit.
    // The input, output and backup hashes are all pinned at compile time.
    internal void Change(bool install, Action close, bool reinstall = false)
    {
        string before = Inspect();
        if (reinstall && (!install || before != Settings.CordPlus))
            throw new IOException("CordPlus changed since setup opened. Reopen the installer and try again.");
        if (!reinstall && before == (install ? Settings.CordPlus : Settings.Original))
            return;
        string stage =
            Path.Combine(Path.GetDirectoryName(Client), "CordPlus-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try
        {
            if (install)
            {
                using (var input = File.OpenRead(before == Settings.Original ? Client : Original))
                using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    created = true;
                    input.CopyTo(output, 1024 * 1024);
                    Settings.WriteUI(output);
                    output.Flush(true);
                    if (Hash(output) != Settings.CordPlus)
                        throw new IOException("The new Discord file failed verification.");
                }
            }
            close();
            if (Inspect() != before)
                throw new IOException("Discord changed during setup. Please try again.");
            if (install)
            {
                // ReplaceFile keeps a byte-exact backup in the same directory.
                File.Replace(stage, Client, File.Exists(Original) ? null : Original);
                created = false;
            }
            else
                File.Replace(Original, Client, null);
            if (Installed() != install)
                throw new IOException("The installed files failed verification.");
        }
        finally
        {
            if (created)
                File.Delete(stage);
        }
    }
}
