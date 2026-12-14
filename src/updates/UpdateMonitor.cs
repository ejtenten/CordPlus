using System;
using System.IO.MemoryMappedFiles;

internal static class UpdateMonitor
{
    const long Current = 1, Available = 2, Unavailable = 3;
    const int RetryAfterErrorMs = 30000;
    const int RefreshIntervalMs = 300000;

    internal static long ReleaseState(byte[] json, Version installed, out string label)
    {
        label = null;
        var feed = Updates.ReadRelease(json);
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
            state = ReleaseState(Updates.FetchFeed(), Phoenix.VersionNumber, out label);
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

    internal static void Run(
        Phoenix phoenix, MemoryMappedViewAccessor view, System.Diagnostics.Process process)
    {
        CheckVersion(phoenix, view, true);
        long checkedAt = Badges.GetTickCount64();
        while (!process.WaitForExit(1000))
        {
            long age = Badges.GetTickCount64() - checkedAt;
            if (view.ReadInt64(BadgeView.Refresh) == 0)
                continue;
            bool failed = view.ReadInt64(BadgeView.VersionState) == Unavailable;
            if (age < (failed ? RetryAfterErrorMs : RefreshIntervalMs))
                continue;

            view.Write(BadgeView.Refresh, 0L);
            CheckVersion(phoenix, view, false);
            checkedAt = Badges.GetTickCount64();
        }
    }
}
