using System;
using System.IO.MemoryMappedFiles;

internal static class UpdateMonitor
{
    // Shared with native/badges/presence.hpp. Only Available can trigger a popup.
    const long Current = 1, Available = 2, Unavailable = 3, CompatibilityUnknown = 4;
    const int RetryAfterErrorMs = 30000;
    const int RefreshIntervalMs = 300000;
    const int LocalCheckMs = 15000;

    internal static long ReleaseState(byte[] json, Version installed, out string label,
        string phoenix = PhoenixCatalog.DefaultVersion, string reference = null)
    {
        label = null;
        var feed = Updates.ReadMetadata(json);
        if (feed == null)
            return Unavailable;
        Version offered = Updates.Parse(feed.version);
        if (offered <= installed)
            return Current;
        if (!Updates.Supports(feed, phoenix, reference))
            return CompatibilityUnknown;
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
                phoenix.ClientVersion.ToString(), phoenix.VerifiedReference);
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

    static void OfferUpdate(Phoenix phoenix, Version target)
    {
        try
        {
            string label;
            if (ReleaseState(Updates.FetchFeed(), Phoenix.VersionNumber, out label,
                    target.ToString()) == Available)
                new UpdateNotice(label, phoenix.ClientWindow(), UpdateNotice.OpenPage).ShowDialog();
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
    }

    static bool CheckLocalUpdate(Phoenix phoenix, Action<Version> unsupported, bool finalAttempt = false)
    {
        try { return phoenix.TryMigration(finalAttempt); }
        catch (UnsupportedPhoenixException build)
        {
            // A nonempty EXE can still be in the middle of an update.
            unsupported(build.ClientVersion);
        }
        catch (System.IO.IOException ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
        catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
        return false;
    }

    internal static void FinishTransition(Phoenix phoenix, Action<int> delay, Action<Version> offer)
    {
        Version pending = null;
        AfterExit(finalAttempt =>
        {
            System.Threading.Mutex installer = null;
            if (!System.IO.Directory.Exists(phoenix.Data) ||
                System.Threading.Mutex.TryOpenExisting(Phoenix.InstallerMutex, out installer))
            {
                if (installer != null) installer.Dispose();
                pending = null;
                return true;
            }
            return CheckLocalUpdate(phoenix, version => pending = version, finalAttempt);
        }, delay);
        // Network requests and popups must not consume the launcher's retry window.
        if (pending != null && phoenix.StillUnsupported(pending)) offer(pending);
    }

    // The launcher sometimes publishes its new target just after Phoenix exits.
    // Stop promptly for manual setup, uninstall or a completed transition.
    internal static void AfterExit(Func<bool, bool> done, Action<int> delay)
    {
        const int retries = 8;
        for (int attempt = 0; attempt <= retries; attempt++)
        {
            if (attempt != 0) delay(1000);
            if (done(attempt == retries)) break;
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
                CheckLocalUpdate(phoenix, target => OfferUpdate(phoenix, target));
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
        FinishTransition(phoenix, System.Threading.Thread.Sleep, target => OfferUpdate(phoenix, target));
    }
}
