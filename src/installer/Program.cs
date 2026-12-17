using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;

[assembly:AssemblyTitle("CordPlus")]
[assembly:AssemblyDescription("CordPlus installer for Discord Phoenix")]
[assembly:AssemblyProduct("CordPlus")]

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        var app = Phoenix.CurrentUser();
        if (args.Length == 0)
            return ShowInstaller(app);

        int pid;
        if (args.Length == 2 && args[0] == "--client" && int.TryParse(args[1], out pid) && pid > 0)
            return Badges.Run(app, pid);
        if (args.Length != 1)
            return 2;

        switch (args[0])
        {
        case "--download":
            return OpenDownload();
        case "--verify-release":
            return VerifyRelease();
        case "--check":
            return CheckInstallation(app);
        case "--check-updates":
            return CheckUpdates(app);
        default:
            return 2;
        }
    }

    static int OpenDownload()
    {
        try
        {
            UpdateNotice.OpenPage(UpdateNotice.DownloadPage);
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    static int VerifyRelease()
    {
        try
        {
            string path = typeof(Program).Assembly.Location;
            ReleasePackage.Verify(File.ReadAllBytes(path));
            ReleasePackage.CheckVersion(path, Phoenix.VersionNumber);
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    static int CheckInstallation(Phoenix app)
    {
        try
        {
            Console.WriteLine(
                app.Installed() ? "CordPlus installed" : "Supported Phoenix " + app.ClientVersion);
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine(e.Message);
            return 1;
        }
    }

    static int CheckUpdates(Phoenix app)
    {
        try
        {
            var release = Updates.Check(app);
            if (release == null)
                return 0;
            string label = Phoenix.Display(Updates.Parse(release.version));
            return new Application().Run(new UpdateNotice(label, app.ClientWindow(), UpdateNotice.OpenPage));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(ex.Message);
            return 1;
        }
    }

    static int ShowInstaller(Phoenix app)
    {
        using (var guard = new Mutex(false, Phoenix.InstallerMutex))
        {
            bool acquired;
            try
            {
                acquired = guard.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }
            if (!acquired)
            {
                MessageBox.Show("The installer is already open.", "CordPlus");
                return 1;
            }
            try
            {
                return new Application().Run(new Installer(app));
            }
            finally
            {
                guard.ReleaseMutex();
            }
        }
    }
}
