using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

internal sealed partial class Phoenix
{
    internal bool Matches(Process process)
    {
        try
        {
            if (process.HasExited)
                return false;
            // A process can be visible before Windows exposes its main module.
            var module = process.MainModule;
            return module != null &&
                   string.Equals(Client, module.FileName, StringComparison.OrdinalIgnoreCase);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private bool VisitRunning(Action<Process> visit)
    {
        bool found = false;
        var processes = Process.GetProcessesByName("Discord");
        try
        {
            foreach (var process in processes)
            {
                if (!Matches(process))
                    continue;
                found = true;
                if (visit != null)
                    visit(process);
            }
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
        return found;
    }

    internal bool Running()
    {
        return VisitRunning(null);
    }

    internal IntPtr ClientWindow()
    {
        IntPtr window = IntPtr.Zero;
        VisitRunning(p =>
                     {
                         if (window == IntPtr.Zero)
                             window = p.MainWindowHandle;
                     });
        return window;
    }

    internal bool Starting()
    {
        bool recent = false;
        VisitRunning(p =>
                     {
                         var age = DateTime.UtcNow - p.StartTime.ToUniversalTime();
                         if (age >= TimeSpan.Zero && age < TimeSpan.FromMinutes(1))
                             recent = true;
                     });
        return recent;
    }

    internal void Close()
    {
        if (!VisitRunning(p =>
                          {
                              if (!p.HasExited)
                                  p.CloseMainWindow();
                          }))
            return;
        for (int i = 0; i < 20 && Running(); ++i)
            Thread.Sleep(200);
        if (!Running())
            return;
        // The user has already requested a restart. Phoenix can minimize to the tray.
        VisitRunning(p =>
                     {
                         if (!p.HasExited)
                         {
                             p.Kill();
                             if (!p.WaitForExit(5000))
                                 throw new IOException("Discord is still running.");
                         }
                     });
        if (Running())
            throw new IOException("Quit Discord from the system tray and try again.");
    }

    internal void Launch()
    {
        CheckVersion();
        using (Process.Start(
            new ProcessStartInfo(Launcher) { WorkingDirectory = Root, UseShellExecute = false }))
        {
        }
    }

    internal bool Started()
    {
        return WaitForClient(Running, Thread.Sleep);
    }

    internal static bool WaitForClient(Func<bool> running, Action<int> wait)
    {
        // The launcher and client share a name. Allow a transient miss during
        // startup, but require a second observation of the actual client.
        const int poll = 250, confirm = 4500;
        for (int elapsed = 0; elapsed < 20000; elapsed += poll)
        {
            if (running())
            {
                wait(confirm);
                if (running())
                    return true;
                elapsed += confirm;
            }
            wait(poll);
        }
        return false;
    }
}
