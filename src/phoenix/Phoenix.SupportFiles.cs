using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed partial class Phoenix
{
    internal string BackgroundFile { get { return Path.Combine(Data, "ImageBackground.cpb"); } }

    Version checkedVersion;
    DateTime checkedWrite;
    long checkedLength;
    DateTime installedWrite;
    long installedLength;

    // Called by the existing client session only. Never stop or launch Discord
    // during a transition, and never replace an existing mod or its backup.
    internal bool KeepOnNewBuild()
    {
        if (!installed || !Directory.Exists(Data)) return false;
        Regular(Data);
        var latest = LatestVersion();
        if (latest == null || (latest < ClientVersion && LauncherTarget() != latest)) return false;
        Phoenix next;
        if (latest == ClientVersion)
        {
            // A repair may restore the stock EXE in place. Never undo an uninstall.
            var current = new FileInfo(Client);
            if ((current.LastWriteTimeUtc == installedWrite && current.Length == installedLength) ||
                !File.Exists(Original) || Running()) return false;
            next = Refresh();
        }
        else
        {
            next = Refresh();
            if (File.Exists(next.Original) || next.Running()) return false;
        }
        if (next.ClientVersion != latest) return false;
        var image = new FileInfo(next.Client);
        DateTime write = image.LastWriteTimeUtc;
        long length = image.Length;
        if (length == 0 || (next.ClientVersion == checkedVersion && write == checkedWrite &&
                            length == checkedLength)) return false;
        bool acquired;
        using (var guard = new Mutex(true, InstallerMutex, out acquired))
        {
            if (!acquired) return false;
            try
            {
                string before = next.Inspect();
                if (before != next.Profile.Original) return false;
                next.ApplyVerified(before, true, () =>
                {
                    if (next.Running() || (latest != ClientVersion && File.Exists(next.Original)))
                        throw new IOException("Phoenix changed during the update.");
                }, false);
                return true;
            }
            catch (UnsupportedPhoenixException)
            {
                checkedVersion = next.ClientVersion;
                checkedWrite = write;
                checkedLength = length;
                throw;
            }
            finally { guard.ReleaseMutex(); }
        }
    }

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
        CleanUpdates(null);
        if (Directory.GetFileSystemEntries(Data).Length == 0)
            Directory.Delete(Data);
    }
}
