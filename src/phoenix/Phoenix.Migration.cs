using System;
using System.IO;
using System.Threading;

internal sealed partial class Phoenix
{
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
    string unsupportedHash;
    internal bool StillUnsupported(Version version)
    {
        if (unsupportedHash == null) return false;
        var next = Refresh();
        return version == next.ClientVersion && File.Exists(next.Client) && new Candidate(next).Matches(skipped);
    }

    DateTime installedWrite;
    long installedLength;

    // Called by the existing client session only. Never stop or launch Discord.
    // A previous CordPlus in a returning folder needs its own verified backup.
    internal bool KeepOnNewBuild()
    {
        return TryMigration(false);
    }

    internal bool TryMigration(bool finalAttempt)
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
        if (image.Matches(skipped))
        {
            // A launcher can preallocate the final length and preserve the
            // timestamp. Recheck content once at exit, without rescanning an
            // unchanged unsupported build or trusting a cached positive.
            if (!finalAttempt || unsupportedHash == null) return false;
            next.CheckVersion();
            if (next.Running() || Hash(next.Client) == unsupportedHash) return false;
        }
        skipped = null;
        unsupportedHash = null;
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
            catch (UnsupportedPhoenixException ex)
            {
                skipped = image;
                unsupportedHash = ex.ImageHash;
                throw;
            }
            finally { guard.ReleaseMutex(); }
        }
    }
}
