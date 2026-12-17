using System;
using System.IO.MemoryMappedFiles;

internal static class UpdateMonitor
{
    const long Current = 1, Available = 2, Unavailable = 3;
    const int RetryAfterErrorMs = 30000;
    const int RefreshIntervalMs = 300000;
    const int LocalCheckMs = 15000;

    internal static long ReleaseState(byte[] json, Version installed, out string label,
        string phoenix = Settings.Version)
    {
        label = null;
        var feed = Updates.ReadRelease(json, phoenix);
        if (feed == null)
            return Unavailable;
        Version offered = Updates.Parse(feed.version);
        if (offered <= installed)
            return Current;
        label = Phoenix.Display(offered);
        return Available;
    }

    static void CheckVersion(Phoenix phoenix, MemoryMappedViewAccessor view, bool startup)
    {
        string label;
        long state;
        try
        {
            state = ReleaseState(Updates.FetchFeed(), Phoenix.VersionNumber, out label,
                phoenix.ClientVersion.ToString());
        }
        catch (Exception)
        {
            view.Write(BadgeView.VersionState, Unavailable);
            return;
        }
        view.Write(BadgeView.VersionState, state);
        if (startup && state == Available && phoenix.Starting())
        {
            try
            {
                var notice = new UpdateNotice(label, phoenix.ClientWindow(), UpdateNotice.OpenPage);
                notice.ShowDialog();
            }
            catch (Exception)
            {
            } // The Settings link remains available.
        }
    }

    static bool CheckLocalUpdate(Phoenix phoenix)
    {
        try { return phoenix.KeepOnNewBuild(); }
        catch (UnsupportedPhoenixException build)
        {
            // Only offer the download page for a release targeting the new client.
            try
            {
                string label;
                if (ReleaseState(Updates.FetchFeed(), Phoenix.VersionNumber, out label,
                        build.ClientVersion.ToString()) == Available)
                    new UpdateNotice(label, phoenix.ClientWindow(), UpdateNotice.OpenPage).ShowDialog();
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
            return true;
        }
        catch (System.IO.IOException ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
        catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
        return false;
    }

    // The launcher sometimes publishes its new target just after Phoenix exits.
    // Stop promptly for manual setup, uninstall or a completed transition.
    internal static void AfterExit(Func<bool> done, Action<int> delay)
    {
        for (int attempt = 0; attempt < 9; attempt++)
        {
            if (attempt != 0) delay(1000);
            if (done()) break;
        }
    }

    internal static void Run(
        Phoenix phoenix, MemoryMappedViewAccessor view, System.Diagnostics.Process process)
    {
        CheckVersion(phoenix, view, true);
        long checkedAt = Badges.GetTickCount64();
        long localCheck = checkedAt;
        while (!process.WaitForExit(1000))
        {
            long now = Badges.GetTickCount64();
            if (now - localCheck >= LocalCheckMs)
            {
                CheckLocalUpdate(phoenix);
                localCheck = now;
            }
            long age = now - checkedAt;
            if (view.ReadInt64(BadgeView.Refresh) == 0)
                continue;
            bool failed = view.ReadInt64(BadgeView.VersionState) == Unavailable;
            if (age < (failed ? RetryAfterErrorMs : RefreshIntervalMs))
                continue;

            view.Write(BadgeView.Refresh, 0L);
            CheckVersion(phoenix, view, false);
            checkedAt = Badges.GetTickCount64();
        }
        AfterExit(() =>
        {
            if (!System.IO.Directory.Exists(phoenix.Data)) return true;
            System.Threading.Mutex installer;
            if (System.Threading.Mutex.TryOpenExisting(Phoenix.InstallerMutex, out installer))
            {
                installer.Dispose();
                return true;
            }
            return CheckLocalUpdate(phoenix);
        }, System.Threading.Thread.Sleep);
    }
}
