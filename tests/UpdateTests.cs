using System;
using System.Diagnostics;
using System.IO;
using System.Text;

// Small, deterministic test images. No real Discord process, profile or network.
internal static class Settings
{
    internal const string Version = "2.0.101321";
    internal static readonly byte[] Stock = Encoding.ASCII.GetBytes("fixture stock");
    internal static readonly byte[] Updated = Encoding.ASCII.GetBytes("fixture updated");
    internal static readonly string Original = Phoenix.Hash(new MemoryStream(Stock));
    internal static readonly string CordPlus = Phoenix.Hash(new MemoryStream(Updated));
    internal static void WriteMapped(FileStream output, PhoenixLayout layout)
    {
        throw new Exception("Test fixtures have no native layout");
    }
    internal static void WriteUI(FileStream output)
    {
        output.SetLength(0);
        output.Write(Updated, 0, Updated.Length);
    }
}

internal static class UpdateTests
{
    static void Check(bool success, string message)
    {
        if (!success)
            throw new Exception(message);
    }

    static void Reject(Action run)
    {
        try
        {
            run();
        }
        catch (InvalidDataException)
        {
            return;
        }
        catch (IOException)
        {
            return;
        }
        throw new Exception("Invalid update was accepted");
    }

    static byte[] Feed(string version,
        string url = "/downloads/cordplus-installer.exe",
        string phoenix = Settings.Version,
        int size = 1000000,
        string architecture = "x64",
        string platform = "windows")
    {
        return Encoding.UTF8.GetBytes("{\"live\":true,\"version\":\"" + version + "\",\"platform\":\"" +
                                      platform + "\",\"architecture\":\"" + architecture +
                                      "\",\"discordPhoenix\":\"" + phoenix + "\",\"downloadUrl\":\"" + url +
                                      "\",\"size\":" + size + ",\"sha256\":\"" + new string('b', 64) + "\"}");
    }

    static void Notifications(Phoenix app)
    {
        Check(Phoenix.Label(new Version(0, 4, 0, 0)) == "0.4.0" &&
                  Phoenix.Display(new Version(0, 4, 0, 0)) == "0.4" &&
                  Phoenix.Display(new Version(0, 6, 0, 0)) == "0.6.0" &&
                  Phoenix.Display(new Version(0, 4, 0, 1)) == "0.4.0.1",
            "Release and display labels");
        var current = new Version(0, 3, 9, 0);
        Check(Updates.Parse("0.3.10") > current && Updates.Parse("0.3.9") == current &&
                  Updates.Parse("0.3.9.1") > current && Updates.Parse("0.4") == Updates.Parse("0.4.0") &&
                  Updates.Parse("1.0.x") == null,
            "Numeric versions");
        Check(Updates.Newer(Feed("0.4.0", "/downloads/CordPlus-0_4_0.exe"), current) != null &&
                  Updates.Newer(Feed("0.4", "/downloads/CordPlus-0_4.exe"), current) != null &&
                  Updates.Newer(Feed("0.4", "/downloads/CordPlus-0_4.exe"), Updates.Parse("0.4.0")) == null,
            "Short versions and versioned downloads");
        foreach (var bad in new[] { Feed("0.3.9"),
                     Feed("0.3.9.0"),
                     Feed("0.3.8"),
                     Feed("1.0.x"),
                     Feed("0.3.10", "https://example.org"),
                     Feed("0.3.10", phoenix: "9.9.9"),
                     Feed("0.3.10", size: 999999999),
                     Feed("0.3.10", architecture: "arm64"),
                     Feed("0.3.10", platform: "macos"),
                     Feed("0.3.10", "/downloads/CordPlus-0_3_8.exe"),
                     new byte[16385],
                     Encoding.UTF8.GetBytes("{broken") })
            Check(Updates.Check(current, () => bad, () => true) == null, "False update notice");

        foreach (string url in new[] { "/downloads/cordplus-installer.exe",
                     "/downloads/CordPlus-0_3_10.exe" })
        {
            int requests = 0;
            var notice = Updates.Check(current,
                () =>
                {
                    ++requests;
                    return Feed("0.3.10", url);
                },
                () => true);
            Check(requests == 1 && notice != null && notice.version == "0.3.10", "One metadata request");
        }
        Check(Updates.Check(current, () => Feed("0.3.10"), () => false) == null, "Discord already closed");
        Check(Updates.Newer(Feed("0.3.10", phoenix: "2.0.200000"), current, "2.0.200000") != null &&
              Updates.Newer(Feed("0.3.10"), current, "2.0.200000") == null,
            "Select updates for the detected Phoenix build");
        Check(!Directory.Exists(app.Data), "Version check wrote files");
        Console.WriteLine("OK  metadata only, compatible newer releases, legacy and versioned filenames");
    }

    static string AddBuild(string root, string version, byte[] bytes)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "phoenix-" + version)).FullName;
        string file = Path.Combine(folder, "Discord.exe");
        File.WriteAllBytes(file, bytes);
        return file;
    }

    static void LauncherSelection(string root)
    {
        var empty = new Phoenix(root);
        Check(empty.ClientVersion == null && empty.Client == null, "No hard-coded Phoenix on a clean PC");
        string first = AddBuild(root, "2.0.101321", Settings.Stock);
        string active = AddBuild(root, "2.0.101652", Settings.Stock);
        string staged = AddBuild(root, "3.0.1", new byte[] { 1, 2, 3 });
        File.WriteAllText(empty.Launcher, "launcher");
        File.WriteAllText(Path.Combine(root, "launcher_settings.toml"), "distribution = 'phoenix' # stable\r\n");
        string state = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "install-state")).FullName,
            "phoenix.toml");
        File.WriteAllText(state, "next = \"2.0.101652\"\r\n");
        var app = empty.Refresh();
        Check(app.Client == active, "The launcher target takes precedence over leftover folders");
        app.Change(true, () => {});
        Directory.CreateDirectory(app.Data);
        Check(!app.KeepOnNewBuild(), "No operation on the current unmodified installation");
        File.WriteAllBytes(active, Settings.Stock);
        Check(app.KeepOnNewBuild() && app.Refresh().Installed() && Phoenix.Hash(app.Original) == Settings.Original,
            "Repair in the same folder retains the verified original");
        File.WriteAllText(state, "next = \"2.0.101321\"");
        Reject(() => app.Change(false, () => { throw new Exception("Stale selection"); }));
        Check(app.KeepOnNewBuild() && app.Refresh().Client == first && app.Refresh().Installed(),
            "Follow an explicit rollback to a compatible client");
        File.WriteAllText(state, "next = \"../2.0.101321\"");
        Check(app.Refresh().Client == staged, "Malformed state cannot supply a path");
        File.WriteAllText(state, "next = \"3.0.2\"");
        Check(app.Refresh().Client == null, "Incomplete launcher target never selects stale folders");
        try
        {
            app.Refresh().Inspect();
            throw new Exception("Incomplete target accepted");
        }
        catch (PhoenixChangedException ex)
        {
            Check(ex.Message == "Discord changed to Phoenix 3.0.2. Reopen the installer.",
                "Transient target is retryable");
        }
        File.WriteAllText(state, "next = \"2.0.101652\"");
        app.Change(false, () => {});
        Check(!app.KeepOnNewBuild() && Phoenix.Hash(active) == Settings.Original,
            "Manual uninstall stays uninstalled");
        Console.WriteLine("OK  launcher target, 2.0.101652 folder, repair, rollback and uninstall");
    }

    static void PhoenixUpdates(string root)
    {
        byte[] stock = Encoding.ASCII.GetBytes("second stock"), mod = Encoding.ASCII.GetBytes("second mod");
        byte[] previous = Encoding.ASCII.GetBytes("older CordPlus");
        var profiles = new[] {
            new PhoenixProfile(Settings.Original, Settings.CordPlus, Settings.WriteUI),
            new PhoenixProfile(Phoenix.Hash(new MemoryStream(stock)), Phoenix.Hash(new MemoryStream(mod)),
                output => { output.SetLength(0); output.Write(mod, 0, mod.Length); },
                Phoenix.Hash(new MemoryStream(previous)))
        };
        string first = AddBuild(root, "2.0.9", Settings.Stock);
        AddBuild(root, "invalid", stock);
        Directory.CreateDirectory(Path.Combine(root, "phoenix-2.0.99"));
        var app = new Phoenix(root, profiles);
        Check(app.Client == first, "Find an older Phoenix without the default folder");
        File.WriteAllText(app.Launcher, "launcher");
        File.WriteAllText(Path.Combine(root, "launcher_settings.toml"), "distribution = \"phoenix\"");
        app.Change(true, () => {});
        Check(app.VerifiedReference == Settings.Version &&
              Updates.ReadRelease(Feed("1.0"), app.ClientVersion.ToString(), app.VerifiedReference) != null &&
              Updates.ReadRelease(Feed("1.0", phoenix: "9.0.1"), app.ClientVersion.ToString(),
                  app.VerifiedReference) == null, "A renamed, verified client can use its reference feed");
        Directory.CreateDirectory(app.Data);
        File.WriteAllText(app.BackgroundFile, "background");
        string prefs = Path.Combine(app.Data, "settings.ini");
        File.WriteAllText(prefs, "preferences");
        string second = AddBuild(root, "2.0.10", stock);
        Reject(() => app.Change(false, () => { throw new Exception("Stale target closed the client"); }));
        using (var guard = new System.Threading.Mutex(false, Phoenix.InstallerMutex))
            Check(!app.KeepOnNewBuild(), "Leave a manual installation alone");
        File.WriteAllBytes(second + ".cordplus-original", Settings.Stock);
        Check(!app.KeepOnNewBuild() && Phoenix.Hash(second) == profiles[1].Original,
            "Never overwrite another installation's backup");
        File.Delete(second + ".cordplus-original");
        Check(app.KeepOnNewBuild(), "Prepare a recognized Phoenix update without a preference file");
        var next = new Phoenix(root, profiles);
        Check(next.Client == second && next.Installed() && next.Profile == profiles[1] &&
              Phoenix.Hash(next.Original) == profiles[1].Original && Phoenix.Hash(first) == Settings.CordPlus &&
              !app.KeepOnNewBuild(), "Select the numeric latest build, use its own backup, never apply twice");
        Check(File.ReadAllText(prefs) == "preferences" && File.ReadAllText(app.BackgroundFile) == "background",
            "Retain plugin and wallpaper settings");
        File.WriteAllBytes(next.Original, Settings.Stock);
        Reject(() => next.Change(false, () => {}));
        File.WriteAllBytes(next.Original, stock);
        File.WriteAllBytes(second, previous);
        Check(app.KeepOnNewBuild() && Phoenix.Hash(second) == profiles[1].CordPlus &&
              Phoenix.Hash(next.Original) == profiles[1].Original && File.ReadAllText(prefs) == "preferences" &&
              File.ReadAllText(app.BackgroundFile) == "background", "Upgrade a returning folder with an older release");
        File.WriteAllBytes(second, stock);
        Check(app.KeepOnNewBuild() && next.Installed(), "Restore a repaired target with a valid backup");
        next.Change(false, () => {});
        Check(Phoenix.Hash(second) == profiles[1].Original, "Restore the correct original");
        next.Change(true, () => {});
        string future = AddBuild(root, "3.1.123456", new byte[] { 1, 2, 3 });
        Reject(() => next.KeepOnNewBuild());
        Check(!next.KeepOnNewBuild(), "Avoid repeatedly reading an unknown build");
        var unknown = new Phoenix(root, profiles);
        Reject(() => unknown.Change(true, () => { throw new Exception("Unknown build closed Discord"); }));
        Check(unknown.Client == future && !File.Exists(unknown.Original) && File.ReadAllBytes(future).Length == 3 &&
              Phoenix.Hash(second) == profiles[1].CordPlus, "No fallback to old folders or writes on unknown builds");
        File.WriteAllBytes(second, previous);
        File.WriteAllBytes(second + ".cordplus-original", Settings.Stock);
        Reject(() => unknown.RestoreInstallations(item => { throw new Exception("Closed before verifying backups"); }));
        Check(Phoenix.Hash(first) == Settings.CordPlus, "Invalid second backup prevents partial uninstall");
        File.WriteAllBytes(second + ".cordplus-original", stock);
        File.Delete(first + ".cordplus-original");
        Reject(() => unknown.RestoreInstallations(item => { throw new Exception("Closed without backup"); }));
        File.WriteAllBytes(first + ".cordplus-original", Settings.Stock);
        Reject(() => unknown.RestoreInstallations(item =>
        {
            if (item.Client == first) File.WriteAllBytes(first, previous);
            else File.WriteAllBytes(second, Settings.Updated);
        }));
        File.WriteAllBytes(first, Settings.Updated);
        File.WriteAllBytes(second, previous);
        File.Delete(unknown.Launcher);
        File.Delete(Path.Combine(root, "launcher_settings.toml"));
        int closed = 0;
        unknown.RestoreInstallations(item =>
        {
            Check(item.Client == first || item.Client == second, "Unknown client closed");
            ++closed;
        });
        Check(closed == 2 && Phoenix.Hash(first) == Settings.Original && Phoenix.Hash(second) == profiles[1].Original &&
              !File.Exists(first + ".cordplus-original") && !File.Exists(second + ".cordplus-original") &&
              File.ReadAllBytes(future).Length == 3 && !File.Exists(unknown.Original),
            "Restore both CordPlus releases independently without a launcher or supported active build");
        unknown.RestoreInstallations(item => { throw new Exception("Already restored"); });
        Check(new Phoenix(Path.Combine(root, "missing")).FindInstallations().Count == 0,
            "Removed Phoenix folders allow cleanup");
        app.CleanRemoval();
        Check(!Directory.Exists(app.Data), "Remove CordPlus data");
        Console.WriteLine("OK  Phoenix discovery, two profiles, automatic upgrade, rollback and unknown builds");
    }

    static void ManualSetup(Phoenix app, string path)
    {
        string label = Phoenix.Label(Phoenix.VersionNumber);
        Check(Path.GetFileName(path) == "CordPlus-" + label.Replace('.', '_') + ".exe", "Installer filename");
        var bytes = File.ReadAllBytes(path);
        ReleasePackage.Verify(bytes);
        bytes[100] ^= 1;
        Reject(() => ReleasePackage.Verify(bytes));
        Reject(() => ReleasePackage.Verify(new byte[37]));
        Reject(() => ReleasePackage.CheckVersion(path, new Version(0, 0, 0, 0)));
        using (var child = Process.Start(
                   new ProcessStartInfo(path, "--apply-update 0.3.8 test") { UseShellExecute = false }))
            Check(child.WaitForExit(10000) && child.ExitCode == 2,
                "Legacy automatic update command must be rejected");

        AddBuild(app.Root, "2.0.101652", Encoding.ASCII.GetBytes("fixture previous"));
        app = app.Refresh();
        File.WriteAllText(app.Launcher, "test");
        File.WriteAllText(Path.Combine(app.Root, "launcher_settings.toml"), "distribution = \"phoenix\"");
        File.WriteAllBytes(app.Original, Settings.Stock);
        Phoenix.Releases[0] = Phoenix.Hash(app.Client);
        Directory.CreateDirectory(app.Data);
        string ini = Path.Combine(app.Data, "settings.ini");
        string prior = app.Updater(new Version(0, 0, 1, 0));
        File.WriteAllText(ini, "prefs");
        File.WriteAllText(prior, "previous checker");
        ReleasePackage.InstallChecker(app, path);
        var checker = app.Updater(Phoenix.VersionNumber);
        Check(Phoenix.Hash(checker) == Phoenix.Hash(path) && !app.Installed(), "Local checker copy");
        int closed = 0;
        app.Change(true, () => ++closed);
        app.PrepareRemoval();
        app.CleanUpdates(checker);
        Check(closed == 1 && app.Installed() && !File.Exists(prior) && File.Exists(checker) &&
                  Phoenix.Hash(app.Removal) == Phoenix.Hash(@"build\Uninstall.exe") &&
                  File.ReadAllText(ini) == "prefs" && Phoenix.Hash(app.Original) == Settings.Original &&
                  Directory.GetFiles(Path.GetDirectoryName(app.Client)).Length == 2,
            "Manual update");
        app.CleanRemoval();
        Check(!Directory.Exists(app.Data), "Uninstall left update files");
        Console.WriteLine(
            "OK  release signature, tamper rejection, no automatic install, manual upgrade and cleanup");
    }

    static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--live")
        {
            var release = Updates.Newer(Updates.FetchFeed(), new Version(0, 0, 0, 0));
            Check(release != null, "Invalid release feed");
            Console.WriteLine("OK  live metadata over HTTPS: CordPlus " + release.version);
            return;
        }
        var dir = Directory.CreateDirectory(Path.Combine("build", "updates-" + Guid.NewGuid().ToString("N")));
        var app = new Phoenix(Path.Combine(dir.FullName, "Discord"));
        try
        {
            Notifications(app);
            LauncherSelection(Path.Combine(dir.FullName, "launcher", "Discord"));
            PhoenixUpdates(Path.Combine(dir.FullName, "versions", "Discord"));
            ManualSetup(app, args[0]);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
