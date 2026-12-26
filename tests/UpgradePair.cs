// Optional release-to-release smoke test. Use previously signed installers
// as input. Use a temporary profile and never start or stop Discord.
using System;
using System.IO;
using System.Linq;
using System.Reflection;

internal static class UpgradePair
{
    const BindingFlags Methods = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic;

    static object Call(Type type, object target, string name, params object[] args)
    {
        return type.GetMethods(Methods)
            .Single(m => m.Name == name && m.GetParameters().Length == args.Length)
            .Invoke(target, args);
    }

    static void Check(bool success, string message)
    {
        if (!success)
            throw new Exception(message);
        Console.WriteLine("OK  " + message);
    }

    static object Instance(Type type, string root)
    {
        return Activator.CreateInstance(type, Methods, null, new object[] { root }, null);
    }

    static void Main(string[] args)
    {
        var old = Assembly.Load(File.ReadAllBytes(args[0]));
        var next = Assembly.Load(File.ReadAllBytes(args[1]));
        if (args.Length == 5 && args[4] == "--rebuild")
            Check(next.GetName().Version == old.GetName().Version, "Testing a rebuild of the same version");
        else
            Check(next.GetName().Version > old.GetName().Version, "Upgrading to a newer release");
        var original = Path.GetFullPath(args[2]);
        string version = old.GetName().Version.ToString();
        var temp = Directory.CreateDirectory(Path.Combine("build", "pair-" + Guid.NewGuid().ToString("N")));
        try
        {
            string root = Directory.CreateDirectory(Path.Combine(temp.FullName, "Discord")).FullName;
            Type prior = old.GetType("Phoenix", true);
            // Installers with multiple profiles select an existing complete
            // folder in their constructor. Populate it before creating Phoenix.
            var phoenixVersion = args.Length > 3 ? new Version(args[3]) : new Version("2.0.101321");
            string folderName = "phoenix-" + phoenixVersion;
            string client = Path.Combine(root, folderName, "Discord.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(client));
            File.Copy(original, client);
            object app = Instance(prior, root);
            Check((string)prior.GetField("Client", Methods).GetValue(app) == client, "Selected " + folderName);
            File.WriteAllText(Path.Combine(root, "launcher_settings.toml"), "distribution = \"phoenix\"");
            File.WriteAllText(Path.Combine(root, "Discord.exe"), "fake launcher");
            // The old installer used two extra arguments for unattended rollback.
            if (old.GetType("ReleasePackage") == null)
            {
                Call(prior,
                    app,
                    "Change",
                    true,
                    (Action)(() =>
                             {}),
                    false,
                    null,
                    null);
                Call(old.GetType("Updates"), null, "Install", app, args[0]);
            }
            else
            {
                Call(prior,
                    app,
                    "Change",
                    true,
                    (Action)(() =>
                             {}),
                    false);
                Call(old.GetType("ReleasePackage"), null, "InstallChecker", app, args[0]);
            }
            string expected = (string)Call(prior, app, "Inspect");
            Check((bool)Call(prior, app, "Installed"), "Installed fixture " + version);
            string prefs = Path.Combine(temp.FullName, "CordPlus", "settings.ini");
            File.WriteAllText(prefs, "[Plugins]\r\nmessage_logger=1\r\n");
            string background = Path.Combine(temp.FullName, "CordPlus", "ImageBackground.cpb");
            File.WriteAllText(background, "saved layout and image bytes");
            Type after = next.GetType("Phoenix", true);
            // The launcher may have already switched to a stock build
            // that the previous installer did not support.
            bool switched = args.Length == 7 && args[4] == "--after-phoenix";
            if (switched)
            {
                original = Path.GetFullPath(args[5]);
                string folder = "phoenix-" + new Version(args[6]);
                client = Path.Combine(root, folder, "Discord.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(client));
                File.Copy(original, client);
                var state = Directory.CreateDirectory(Path.Combine(root, "install-state"));
                File.WriteAllText(Path.Combine(state.FullName, "phoenix.toml"), "next = \"" + args[6] + "\"");
            }
            object fresh = Instance(after, root);
            if (switched)
                Check((string)after.GetField("Client", Methods).GetValue(fresh) == client &&
                    !(bool)Call(after, fresh, "Installed"), "Selected new stock Phoenix after launcher switch");
            else
                Check((string)Call(after, fresh, "Inspect") == expected, "New installer recognizes prior image");
            Call(next.GetType("ReleasePackage"), null, "InstallChecker", fresh, args[1]);
            int closes = 0;
            Call(after, fresh, "Change", true, (Action)(() => ++closes), false);
            Call(after, fresh, "PrepareRemoval");
            var checker = (string)Call(after, fresh, "Updater", next.GetName().Version);
            Call(after, fresh, "CleanUpdates", checker);
            Check(closes == 1 && (bool)Call(after, fresh, "Installed") &&
                      (string)Call(after, fresh, "Inspect") != expected,
                "Manually upgraded to " + next.GetName().Version);
            Check(File.ReadAllText(background) == "saved layout and image bytes", "Preserved saved background");
            Check(File.ReadAllText(prefs) == "[Plugins]\r\nmessage_logger=1\r\n" && File.Exists(checker) &&
                      Directory.GetFiles(Path.GetDirectoryName(checker), "Update-*.exe").Length == 1 &&
                      File.ReadAllBytes(checker).SequenceEqual(File.ReadAllBytes(args[1])),
                "Preserved preferences and kept only the new local checker");
            // The release build uses the real installer mutex. A separate
            // ProfileMigration test covers the handoff while setup is open.
            if (switched || (args.Length == 5 && args[4] == "--upgrade-only"))
            {
                Call(after, fresh, "Change", false, (Action)(() => {}), false);
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var stock = File.OpenRead(original))
                using (var restored = File.OpenRead(client))
                    Check(sha.ComputeHash(stock).SequenceEqual(sha.ComputeHash(restored)) &&
                        !File.Exists(client + ".cordplus-original"), "Restored original after direct upgrade");
            }
            else if (after.GetMethod("KeepOnNewBuild", Methods) != null)
            {
                // Simulate a launcher moving the same verified executable to a new folder.
                var folder = Directory.CreateDirectory(Path.Combine(root, "phoenix-3.0.200000"));
                string moved = Path.Combine(folder.FullName, "Discord.exe");
                File.Copy(original, moved);
                Check((bool)Call(after, fresh, "KeepOnNewBuild"), "Migrated to the new Phoenix folder");
                object migrated = Instance(after, root);
                Check((string)after.GetField("Client", Methods).GetValue(migrated) == moved &&
                      (bool)Call(after, migrated, "Installed") && File.Exists(moved + ".cordplus-original") &&
                      File.ReadAllText(background) == "saved layout and image bytes" &&
                      File.ReadAllText(prefs) == "[Plugins]\r\nmessage_logger=1\r\n",
                    "Verified migration of the same executable and retained user data");
            }
        }
        finally
        {
            temp.Delete(true);
        }
    }
}
