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

    static void Main(string[] args)
    {
        // Only tmp directories created by this test are ever changed.
        string container = Path.GetFullPath(Path.Combine("build", "fixture-" + Guid.NewGuid().ToString("N")));
        string path = Path.Combine(container, "Discord");
        var client = new Phoenix(path);
        Directory.CreateDirectory(Path.GetDirectoryName(client.Client));
        string config = Path.Combine(path, "launcher_settings.toml");
        int closes = 0;
        Action close = () => ++closes;
        try
        {
            File.WriteAllText(client.Launcher, "test");
            File.WriteAllText(client.Client, "wrong file");
            File.WriteAllText(config, "distribution = \"electron\"\r\n");
            Fails(() => client.Change(true, close), "classic distribution rejected");
            File.WriteAllText(config, "distribution = \"phoenix\"\r\n");
            Fails(() => client.Change(true, close), "wrong hash rejected");
            File.Copy(args[0], client.Client, true);
            string newer = Directory.CreateDirectory(Path.Combine(path, "phoenix-2.0.999999")).FullName;
            string future = Path.Combine(newer, "Discord.exe");
            File.WriteAllText(future, "future");
            Fails(() => client.Change(true, close), "newer build rejected");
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
