using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed partial class Phoenix
{
    internal string BackgroundFile { get { return Path.Combine(Data, "ImageBackground.cpb"); } }

    internal string Updater(Version version)
    {
        return Path.Combine(Data, "Update-" + Label(version) + ".exe");
    }

    internal void CleanUpdates(string keep)
    {
        if (!Directory.Exists(Data))
            return;
        Regular(Data);
        foreach (string file in Directory.GetFiles(Data, "Update-*.exe"))
        {
            if (String.Equals(file, keep, StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(Path.GetFileName(file), @"\AUpdate-\d+\.\d+\.\d+(\.\d+)?\.exe\z"))
                continue;
            try
            {
                Regular(file);
                DeleteChecker(file);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    static void DeleteChecker(string path)
    {
        // Allow a closing client to withdraw its short-lived entry.
        const int maxRetries = 32;
        for (int attempt = 0;; ++attempt)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (IOException)
            {
                if (attempt >= maxRetries)
                    throw;
                Thread.Sleep(200);
            }
        }
    }

    internal void PrepareRemoval()
    {
        Directory.CreateDirectory(Data);
        Regular(Data);
        string tmp = Path.Combine(Data, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var input = typeof(Phoenix).Assembly.GetManifestResourceStream("CordPlus.Remove"))
            using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (input == null)
                    throw new IOException("The CordPlus uninstaller is missing.");
                input.CopyTo(output);
                output.Flush(true);
            }
            if (File.Exists(Removal))
            {
                Regular(Removal);
                File.Replace(tmp, Removal, null);
            }
            else
                File.Move(tmp, Removal);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }

    internal void CleanRemoval()
    {
        if (!Directory.Exists(Data))
            return;
        Regular(Data);
        if (File.Exists(Removal))
        {
            Regular(Removal);
            // Windows locks an executing image until its process exits.
            if (String.Equals(typeof(Phoenix).Assembly.Location, Removal, StringComparison.OrdinalIgnoreCase))
                File.Move(Removal,
                    Path.Combine(Path.GetTempPath(), "CordPlus-" + Guid.NewGuid().ToString("N") + ".tmp"));
            else
                File.Delete(Removal);
        }
        foreach (string path in new[] { Path.Combine(Data, "settings.ini"), BackgroundFile, Path.Combine(Data, "keep-after-update") })
            if (File.Exists(path))
            {
                Regular(path);
                File.Delete(path);
            }
        string plugins = Path.Combine(Data, "Plugins");
        if (Directory.Exists(plugins))
        {
            Regular(plugins);
            foreach (var file in Directory.GetFiles(plugins, "cordplus-community-*.json"))
            {
                if (!Regex.IsMatch(Path.GetFileName(file), @"\Acordplus-community-[a-z][a-z0-9_]{1,39}\.json\z"))
                    continue;
                Regular(file);
                File.Delete(file);
            }
            if (Directory.GetFileSystemEntries(plugins).Length == 0) Directory.Delete(plugins);
        }
        CleanUpdates(null);
        if (Directory.GetFileSystemEntries(Data).Length == 0)
            Directory.Delete(Data);
    }
}
