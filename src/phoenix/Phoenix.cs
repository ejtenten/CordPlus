using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

// The folder only identifies a candidate. The original, installed image
// and backup must all belong to the same verified profile.
internal sealed class PhoenixProfile
{
    internal readonly string Original, CordPlus;
    internal readonly Action<FileStream> WriteUI;
    internal readonly string[] Previous;
    internal string Reference;

    internal PhoenixProfile(string original, string cordPlus, Action<FileStream> writeUI, params string[] previous)
    {
        Original = original;
        CordPlus = cordPlus;
        WriteUI = writeUI;
        Previous = previous;
    }

    internal bool Recognizes(string hash)
    {
        return hash != null && (hash == Original || hash == CordPlus || Array.IndexOf(Previous, hash) >= 0);
    }
}

internal sealed class UnsupportedPhoenixException : IOException
{
    internal readonly Version ClientVersion;
    internal string ImageHash;

    internal UnsupportedPhoenixException(Version version)
        : base("Phoenix " + version + " was found. This CordPlus release does not recognize its Discord.exe. No files were changed.")
    {
        ClientVersion = version;
    }
}

internal sealed class PhoenixChangedException : IOException
{
    internal PhoenixChangedException(Version version)
        : base("Discord changed to Phoenix " + version + ". Reopen the installer.") {}
}

internal sealed class InvalidBackupException : IOException
{
    internal InvalidBackupException(string message) : base(message) {}
}

internal sealed partial class Phoenix
{
    internal static readonly Version VersionNumber = typeof(Phoenix).Assembly.GetName().Version;
    internal static string Label(Version v)
    {
        return v.Revision == 0 ? v.ToString(3) : v.ToString();
    }
    internal static string Display(Version v)
    {
        return v.Build == 0 && v.Revision == 0 && v < new Version(0, 6, 0, 0) ? v.ToString(2) : Label(v);
    }

    internal readonly string Root, Client, Launcher, Original, Data, Removal;
    internal readonly Version ClientVersion;
    static readonly PhoenixProfile[] Bundled = PhoenixCatalog.Active;
    readonly PhoenixProfile[] profiles;
    PhoenixProfile verified;
    // Pinned only by the interactive installer. Never add an unlisted build
    // to the profiles used by the background updater or the uninstaller.
    string reinstallSource;
    internal bool PendingReinstall { get { return reinstallSource != null; } }
    internal Version SetupVersion { get; private set; }
    string setupSource;
    bool installed;
    internal PhoenixProfile Profile { get { return verified ?? profiles[0]; } }
    // The launcher can move an identical client to a new version folder.
    // Only an inspected, installed image can supply an alternate feed version.
    internal string VerifiedReference
    {
        get
        {
            if (!installed) return null;
            var reference = Array.Find(Bundled, p => p.Original == verified.Original);
            return reference == null ? null : reference.Reference;
        }
    }

#if CORDPLUS_TESTS
    // Test profiles must neither block nor depend on an open installer.
    internal static readonly string InstallerMutex = @"Local\CordPlus-Test-" + Guid.NewGuid().ToString("N");
#else
    internal const string InstallerMutex = @"Local\CordPlus-Settings-Installer";
#endif

    internal static Phoenix CurrentUser()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new Phoenix(Path.Combine(local, "Discord"));
    }

    internal Phoenix(string root) : this(root, Bundled) {}

    internal Phoenix(string root, PhoenixProfile[] supported) : this(root, supported, null) {}

    Phoenix(string root, PhoenixProfile[] supported, Version removalVersion)
    {
        profiles = supported;
        Root = Path.GetFullPath(root);
        Launcher = Path.Combine(Root, "Discord.exe");
        // Report access errors inside Inspect, where setup can display them.
        try { ClientVersion = removalVersion ?? LatestVersion(); }
        catch (IOException) {}
        catch (UnauthorizedAccessException) {}
        if (ClientVersion != null)
        {
            Client = ClientPath(ClientVersion);
            Original = Client + ".cordplus-original";
        }
        Data = Path.Combine(Path.GetDirectoryName(Root), "CordPlus");
        Removal = Path.Combine(Data, "Uninstall.exe");
    }

    internal Phoenix Refresh()
    {
        return new Phoenix(Root, profiles);
    }

    string ClientPath(Version version)
    {
        return Path.Combine(Root, "phoenix-" + version, "Discord.exe");
    }

    // The launcher can roll back or leave a higher, inactive folder on disk.
    // Read only a numeric version from its state, never a path.
    Version LauncherTarget()
    {
        string state = Path.Combine(Root, "install-state");
        if (!Directory.Exists(state)) return null;
        Regular(state);
        string path = Path.Combine(state, "phoenix.toml");
        if (!File.Exists(path)) return null;
        Regular(path);
        var target = Regex.Match(File.ReadAllText(path),
            @"(?m)^[ \t]*next[ \t]*=[ \t]*([""'])([0-9.]+)\1[ \t]*(?:#.*)?\r?$");
        Version number;
        string label = target.Groups[2].Value;
        return Version.TryParse(label, out number) && number.ToString() == label ? number : null;
    }

    static bool TryFolderVersion(string directory, out Version version)
    {
        string label = Path.GetFileName(directory).Substring("phoenix-".Length);
        return Version.TryParse(label, out version) && version.ToString() == label;
    }

    Version LatestVersion()
    {
        if (!Directory.Exists(Root)) return null;
        Regular(Root);
        var target = LauncherTarget();
        if (target != null) return File.Exists(ClientPath(target)) ? target : null;
        Version latest = null;
        foreach (string dir in Directory.EnumerateDirectories(Root, "phoenix-*"))
        {
            Version number;
            if (!TryFolderVersion(dir, out number) ||
                (latest != null && number <= latest) ||
                !File.Exists(Path.Combine(dir, "Discord.exe")))
                continue;
            latest = number;
        }
        return latest;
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
        if (!File.Exists(Launcher))
            throw new IOException("Discord launcher not found in " + Root + ". Install Discord for this user.");
        Version latest = LatestVersion();
        if (latest == null)
        {
            Version pending = LauncherTarget();
            if (pending != null) throw new PhoenixChangedException(pending);
        }
        if (latest == null)
            throw new IOException("No Phoenix client found in " + Root + ". Enable Phoenix and open Discord once.");
        if (latest != ClientVersion || !File.Exists(Client))
            throw new PhoenixChangedException(latest);
        Regular(Root);
        Regular(Launcher);
        Regular(Path.GetDirectoryName(Client));
        Regular(Client);
        string config = Path.Combine(Root, "launcher_settings.toml");
        if (File.Exists(config)) Regular(config);
        if (!File.Exists(config) ||
            !Regex.IsMatch(File.ReadAllText(config), @"(?m)^[ \t]*distribution[ \t]*=[ \t]*(?:""phoenix""|'phoenix')[ \t]*(?:#.*)?\r?$"))
            throw new IOException(
                "Enable Phoenix in Discord settings and open Discord once before installing CordPlus.");
    }

    internal string Inspect()
    {
        CheckVersion();
        string current = Hash(Client);
        CheckVersion();
        try { return VerifyImage(current); }
        catch (UnsupportedPhoenixException ex)
        {
            ex.ImageHash = current;
            throw;
        }
    }

    internal string InspectForSetup()
    {
        string current = InspectSetupImage();
        SetupVersion = current == Profile.Original ? null : ReadCordPlusVersion();
        setupSource = current;
        return current;
    }

    string InspectSetupImage()
    {
        try { return Inspect(); }
        catch (UnsupportedPhoenixException ex)
        {
            if (verified != null || ex.ImageHash == null || !File.Exists(Original) ||
                Array.Exists(PhoenixCatalog.Retired, p => p.Recognizes(ex.ImageHash))) throw;
            Regular(Original);
            if (!MatchesCordPlusBackup()) throw;

            // Select the writer exclusively from the clean backup. For a
            // relocated build this still requires the signed Discord image
            // and the full compatibility scan.
            string original = Hash(Original);
            var profile = Array.Find(profiles, p => p.Original == original);
            if (profile == null && profiles == Bundled) profile = ResolveProfile(original);
            if (profile == null || profile.WriteUI == null || profile.Original != original) throw;
            verified = profile;
            reinstallSource = ex.ImageHash;
            return Inspect();
        }
    }

    string VerifyImage(string current, bool removing = false)
    {
        var profile = Array.Find(profiles, p => p.Recognizes(current));
        if (PendingReinstall)
        {
            if (removing || current != reinstallSource)
                throw new IOException("Discord changed during setup. Reopen the installer.");
            profile = verified;
        }
        if (profile == null && verified != null && verified.Recognizes(current)) profile = verified;
        if (profile == null && profiles == Bundled)
        {
            // A retired image must never re-enter installation through the layout scanner.
            profile = Array.Find(PhoenixCatalog.Retired, p => p.Recognizes(current));
            if (profile == null) profile = ResolveProfile(current);
        }
        if (profile == null || (!removing && profile.WriteUI == null))
            throw new UnsupportedPhoenixException(ClientVersion);
        if (verified != null && verified != profile)
            throw new IOException("Discord changed during setup. Reopen the installer.");
        if (File.Exists(Original))
        {
            Regular(Original);
            if (Hash(Original) != profile.Original)
                throw new InvalidBackupException(
                    "The original backup failed verification. Repair Discord and try again.");
        }
        else if (current != profile.Original)
            throw new InvalidBackupException("The original backup is missing. Run the Discord installer to restore it.");
        verified = profile;
        installed = current == profile.CordPlus;
        if (installed)
        {
            var file = new FileInfo(Client);
            installedWrite = file.LastWriteTimeUtc;
            installedLength = file.Length;
        }
        return current;
    }

    internal bool Installed()
    {
        return Inspect() == Profile.CordPlus;
    }

    // Prepare everything first, before asking the desktop client to exit.
    // Both the bundled and relocated paths pin the input, output and backup
    // before a live file can be replaced.
    internal void Change(bool install, Action close, bool reinstall = false)
    {
        string before = Inspect();
        ApplyVerified(before, install, close, reinstall);
    }

    string CheckSetupSource()
    {
        string before = Inspect();
        if (before != setupSource)
            throw new IOException("CordPlus changed since setup opened. Reopen the installer and try again.");
        return before;
    }

    // The label describes the version change. Only the inspected file
    // determines whether we must force replacement or use the repair path.
    internal void InstallForSetup(Action close)
    {
        string before = CheckSetupSource();
        ApplyVerified(before, true, close, PendingReinstall || before == Profile.CordPlus);
    }

    void ApplyVerified(string before, bool install, Action close, bool reinstall, Action beforeReplace = null)
    {
        var profile = Profile;
        if ((PendingReinstall && !reinstall) ||
            (reinstall && (!install || before != (reinstallSource ?? profile.CordPlus))))
            throw new IOException("CordPlus changed since setup opened. Reopen the installer and try again.");
        if (!reinstall && before == (install ? profile.CordPlus : profile.Original))
            return;
        string stage =
            Path.Combine(Path.GetDirectoryName(Client), "CordPlus-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try
        {
            if (install)
            {
                using (var input = File.OpenRead(before == profile.Original ? Client : Original))
                using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    created = true;
                    input.CopyTo(output, 1024 * 1024);
                    profile.WriteUI(output);
                    output.Flush(true);
                    if (Hash(output) != profile.CordPlus)
                        throw new IOException("The new Discord file failed verification.");
                }
            }
            CheckVersion();
            close();
            if (Inspect() != before)
                throw new IOException("Discord changed during setup. Please try again.");
            // Hashing a large backup can take seconds. The launcher may have
            // changed its target or started that client in the meantime.
            CheckVersion();
            if (beforeReplace != null) beforeReplace();
            if (install)
            {
                // ReplaceFile keeps a byte-exact backup in the same directory.
                File.Replace(stage, Client, File.Exists(Original) ? null : Original);
                created = false;
                reinstallSource = null;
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
