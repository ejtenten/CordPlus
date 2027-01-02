using System;
using System.IO;
using System.Threading.Tasks;

internal sealed partial class Installer
{
    // An idempotent install can complete without closing the client.
    // Keep these facts separate so rollback can also handle a late restart.
    sealed class SetupAttempt
    {
        internal readonly Operation Selected;
        internal readonly bool Install;
        internal readonly string ExpectedHash;
        internal bool Closed, Changed, Restarting;

        internal SetupAttempt(Operation selected, PhoenixProfile profile)
        {
            Selected = selected;
            Install = selected != Operation.Uninstall;
            ExpectedHash = Install ? profile.CordPlus : profile.Original;
        }

        internal string InitialStatus()
        {
            if (Selected == Operation.Reinstall)
                return "Reinstalling CordPlus";
            return Install ? "Preparing CordPlus" : "Preparing to restore Discord";
        }
    }

    async Task ApplyChange(Operation selected)
    {
        applying = true;
        var attempt = new SetupAttempt(selected, phoenix.Profile);
        Wait(attempt.InitialStatus());
        string message;
        bool refresh = false;
        try
        {
            await Task.Run(() => phoenix.Inspect());
            if (attempt.Install)
                await Task.Run(
                    () => ReleasePackage.InstallChecker(phoenix, typeof(Installer).Assembly.Location));

            await Task.Run(() => ChangeFiles(attempt));
            attempt.Changed = true;
            if (attempt.Install)
                phoenix.PrepareRemoval();
            else
                phoenix.CleanRemoval();

            if (attempt.Closed)
                await Restart(attempt);
            if (await Task.Run(() => phoenix.Inspect()) != attempt.ExpectedHash)
                throw new IOException("The Discord files changed during setup.");

            if (attempt.Install)
                phoenix.CleanUpdates(phoenix.Updater(Phoenix.VersionNumber));
            FinishSuccess(selected);
            return;
        }
        catch (PhoenixChangedException ex)
        {
            refresh = !attempt.Closed && !attempt.Changed;
            message = ex.Message;
        }
        catch (Exception ex)
        {
            message = ex.Message;
        }

        if (refresh) await InspectClient();
        else await HandleFailure(attempt, message);
    }

    void ChangeFiles(SetupAttempt attempt)
    {
        Action close = () =>
        {
            Dispatcher.Invoke(() => Wait("Closing Discord"));
            phoenix.Close();
            attempt.Closed = true;
            Dispatcher.Invoke(() => Wait("Verifying files"));
        };
        if (attempt.Install)
            phoenix.InstallForSetup(close);
        else
            phoenix.RestoreInstallations(item =>
            {
                if (item.Client == phoenix.Client) close();
                else item.Close();
            });
    }

    async Task Restart(SetupAttempt attempt)
    {
        Wait("Restarting Discord");
        attempt.Restarting = true;
        phoenix.Launch();
        if (!await Task.Run(() => phoenix.Started()))
            throw new IOException("Could not confirm that Discord started.");
        attempt.Restarting = false;
    }

    void RestoreOriginal()
    {
        phoenix.Change(false,
            () =>
            {
                if (phoenix.Running())
                    throw new IOException("Discord is already running.");
            });
    }

    async Task HandleFailure(SetupAttempt attempt, string message)
    {
        try
        {
            if (attempt.Closed && !phoenix.Running())
            {
                if (attempt.Changed && attempt.Install && await Task.Run(() => phoenix.Installed()))
                {
                    Wait("Restoring Discord");
                    await Task.Run((Action)RestoreOriginal);
                    attempt.Restarting = false;
                    message += " The original Discord app has been restored.";
                }
                // Never restart an unrecognized image when repair was interrupted.
                if (!phoenix.PendingReinstall && (!attempt.Changed || attempt.Install))
                    phoenix.Launch();
            }
        }
        catch (Exception restore)
        {
            message += "\n" + restore.Message;
        }

        // A late start can cancel rollback. Check both sides of the file inspection.
        if (attempt.Restarting)
        {
            try
            {
                if (await Task.Run(() => ConfirmLateStart(attempt.ExpectedHash)))
                {
                    FinishSuccess(attempt.Selected);
                    return;
                }
            }
            catch (Exception ex)
            {
                message = ex.Message;
            }
        }
        Finish("Check your installation", message);
    }

    bool ConfirmLateStart(string expectedHash)
    {
        return phoenix.Running() && phoenix.Inspect() == expectedHash && phoenix.Running();
    }
}
