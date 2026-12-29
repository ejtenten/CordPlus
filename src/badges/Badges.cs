using System;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;

// One local worker per running Phoenix. No socket or disk I/O in a render callback.
// Only the owner's id crosses the local mapping. Peer ids never leave the UI.
internal static class Badges
{
    const int RefreshIntervalMs = 30000;
    const int SlotSeconds = 900;

    [DllImport("kernel32.dll")]
    internal static extern long GetTickCount64();

    internal static void Worker(MemoryMappedViewAccessor view, Func<bool> running, Func<string, string> send)
    {
        long previous = -1, next = 0;
        string nonce = null;
        ulong owner = 0;
        try
        {
            while (running())
            {
                long revision;
                ulong id;
                bool read;
                if (!BadgeView.TryRead(view, out revision, out id, out read))
                    continue;
                if (nonce != null && id != owner)
                {
                    BadgeProtocol.Withdraw(nonce, send);
                    nonce = null;
                    continue;
                }
                long now = GetTickCount64();
                if (id == 0 || (previous == revision && now < next))
                    continue;
                if (nonce == null)
                    nonce = Guid.NewGuid().ToString("N");
                owner = id;
                previous = revision;
                next = now + RefreshIntervalMs;
                long slot = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / SlotSeconds;
                string request = BadgeProtocol.Request(read, nonce, id, slot);
                if (!BadgeView.IsCurrent(view, revision))
                    continue;
                try
                {
                    string response = send(request);
                    if (read)
                        BadgeView.Publish(view, revision, slot, BadgeProtocol.Parse(response, slot, now));
                }
                catch (Exception)
                {
                    // A previous response retains only its original lifetime.
                }
            }
        }
        finally
        {
            if (nonce != null)
                BadgeProtocol.Withdraw(nonce, send);
        }
    }

    internal static int Run(Phoenix phoenix, int pid)
    {
        try
        {
            using (var process = Process.GetProcessById(pid))
            {
                if (!phoenix.Matches(process))
                    return 1;
                string checker = phoenix.Updater(Phoenix.VersionNumber);
                if (!string.Equals(
                        typeof(Badges).Assembly.Location, checker, StringComparison.OrdinalIgnoreCase))
                    return 1;
                if (!phoenix.Installed())
                    return 1;

                RunSession(phoenix, process, pid);
            }
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    static void RunSession(Phoenix phoenix, Process process, int pid)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        using (var mapping = MemoryMappedFile.OpenExisting(@"Local\CordPlus.Badges." + pid))
        using (var view = mapping.CreateViewAccessor(0, BadgeView.Capacity))
        using (var http = BadgeProtocol.CreateClient())
        using (var owner = Process.GetProcessById(pid))
        using (var catalog = new LibraryClient())
        using (var plugins = new PluginSession(phoenix.Data, view, pid, catalog))
        {
            // Each thread waits on its own handle. Keep the mapping and HTTP client
            // alive until the presence worker finishes its last withdrawal.
            var presence = new Thread(
                () =>
                    Worker(view, () => !owner.WaitForExit(350), body => BadgeProtocol.Exchange(http, body)));
            var background = new Thread(() => BackgroundSession.Run(pid, view, phoenix.BackgroundFile));
            background.SetApartmentState(ApartmentState.STA);
            background.Start();
            presence.Start();
            try
            {
                UpdateMonitor.Run(phoenix, view, process);
            }
            finally
            {
                presence.Join();
                background.Join();
            }
        }
    }
}
