using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed partial class Phoenix
{
    internal string BackgroundFile { get { return Path.Combine(Data, "ImageBackground.cpb"); } }

    // Only a negative cache. Any candidate for installation still goes
    // through Inspect, including a full hash of an existing backup.
    sealed class Candidate
    {
        internal readonly Version Version;
        readonly DateTime write, backupWrite;
        internal readonly long Length;
        readonly long backupLength;

        internal Candidate(Phoenix app)
        {
            Version = app.ClientVersion;
            var file = new FileInfo(app.Client);
            write = file.LastWriteTimeUtc;
            Length = file.Length;
            var backup = new FileInfo(app.Original);
            backupWrite = backup.LastWriteTimeUtc;
            backupLength = backup.Exists ? backup.Length : -1;
        }

        internal bool Matches(Candidate other)
        {
            return other != null && Version == other.Version && write == other.write &&
                   Length == other.Length && backupWrite == other.backupWrite && backupLength == other.backupLength;
        }
    }

    Candidate skipped;
    bool unsupported;
    internal bool StillUnsupported(Version version)
    {
        if (!unsupported) return false;
        var next = Refresh();
        return version == next.ClientVersion && File.Exists(next.Client) && new Candidate(next).Matches(skipped);
    }

    DateTime installedWrite;
    long installedLength;

    // Called by the existing client session only. Never stop or launch Discord.
    // A previous CordPlus in a returning folder needs its own verified backup.
    internal bool KeepOnNewBuild()
    {
        if (!installed || !Directory.Exists(Data)) return false;
        Regular(Data);
        var next = Refresh();
        var latest = next.ClientVersion;
        if (latest == null || (latest < ClientVersion && LauncherTarget() != latest)) return false;
        if (latest == ClientVersion)
        {
            // A repair may restore the stock EXE in place. Never undo an uninstall.
            var current = new FileInfo(Client);
            if ((current.LastWriteTimeUtc == installedWrite && current.Length == installedLength) ||
                !File.Exists(Original)) return false;
        }
        var image = new Candidate(next);
        if (image.Matches(skipped)) return false;
        skipped = null;
        unsupported = false;
        if (image.Length == 0 || next.Running()) return false;
        bool acquired;
        using (var guard = new Mutex(true, InstallerMutex, out acquired))
        {
            if (!acquired) return false;
            try
            {
                string before;
                try { before = next.Inspect(); }
                catch (InvalidBackupException)
                {
                    skipped = image;
                    return false;
                }
                if (before == next.Profile.CordPlus)
                {
                    skipped = image;
                    return false;
                }
                // Inspect only accepts stock or a recorded install of this
                // profile. Never infer ownership from the backup name alone.
                bool hasBackup = File.Exists(next.Original);
                if (before != next.Profile.Original && !hasBackup) return false;
                next.ApplyVerified(before, true, () => {}, false, () =>
                {
                    if (!Directory.Exists(Data) || next.Running() || hasBackup != File.Exists(next.Original))
                        throw new IOException("Phoenix changed during the update.");
                });
                return true;
            }
            catch (UnsupportedPhoenixException)
            {
                skipped = image;
                unsupported = true;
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
