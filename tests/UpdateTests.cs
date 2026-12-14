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
        Check(!Directory.Exists(app.Data), "Version check wrote files");
        Console.WriteLine("OK  metadata only, compatible newer releases, legacy and versioned filenames");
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

        Directory.CreateDirectory(Path.GetDirectoryName(app.Client));
        File.WriteAllText(app.Launcher, "test");
        File.WriteAllText(Path.Combine(app.Root, "launcher_settings.toml"), "distribution = \"phoenix\"");
        File.WriteAllBytes(app.Original, Settings.Stock);
        File.WriteAllText(app.Client, "fixture previous");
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
            ManualSetup(app, args[0]);
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
