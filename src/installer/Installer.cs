using System;
using System.Threading.Tasks;
using System.Windows;

internal sealed partial class Installer : Window
{
    Phoenix phoenix;
    internal enum Operation
    {
        Install,
        Update,
        Reinstall,
        Uninstall
    }
    Operation operation;
    bool working, finished, applying;

    internal Installer(Phoenix client)
    {
        phoenix = client;
        CreateView();
        primary.Click += async (sender, e) =>
        {
            if (working) return;
            if (finished)
                Close();
            else
                await ApplyChange(operation);
        };
        remove.Click += async (sender, e) =>
        {
            if (!working && !finished)
                await ApplyChange(Operation.Uninstall);
        };
        Closing += (sender, e) =>
        {
            if (applying)
                e.Cancel = true;
        };
        Wait("Checking Discord Phoenix");
        Loaded += async (sender, e) =>
        {
            StartMotion();
            await InspectClient();
        };
    }

    async Task InspectClient()
    {
        finished = applying = false;
        heading.Text = "CordPlus";
        Wait("Checking Discord Phoenix");
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (attempt > 0)
                {
                    await Task.Delay(1000);
                    if (!IsLoaded) return;
                }
                phoenix = phoenix.Refresh();
                string fingerprint = await Task.Run(() => phoenix.InspectForSetup());
                if (IsLoaded)
                    Ready(fingerprint);
                return;
            }
            catch (PhoenixChangedException ex)
            {
                if (!IsLoaded) return;
                if (attempt < 2) continue;
                Finish("Setup unavailable", ex.Message);
                return;
            }
            catch (UnsupportedPhoenixException ex)
            {
                if (IsLoaded) ShowCompatibility(ex);
                return;
            }
            catch (Exception ex)
            {
                if (IsLoaded)
                    Finish("Setup unavailable", ex.Message);
                return;
            }
        }
    }

    internal void ShowCompatibility(UnsupportedPhoenixException error)
    {
        Finish("Phoenix " + error.ClientVersion, error.Message);
    }

    internal void Ready(string fingerprint)
    {
        if (fingerprint == phoenix.Profile.Original)
            operation = Operation.Install;
        else if (phoenix.SetupVersion != null && phoenix.SetupVersion < Phoenix.VersionNumber)
            operation = Operation.Update;
        else
            operation = Operation.Reinstall;
        ShowAction("CordPlus",
            operation.ToString(),
            "Save your work first. Discord will restart.",
            operation != Operation.Install);
    }

    internal void Wait(string status)
    {
        working = true;
        actions.Visibility = Visibility.Collapsed;
        closeButton.IsEnabled = !applying;
        detail.Text = status;
        dots.Visibility = Visibility.Visible;
    }

    void ShowAction(string title, string button, string message, bool canRemove)
    {
        working = applying = false;
        dots.Visibility = Visibility.Collapsed;
        heading.Text = title;
        detail.Text = message;
        detail.ToolTip = message.Length > 160 ? message : null;
        primary.Content = button;
        primary.Width = canRemove ? 180 : 216;
        remove.Visibility = canRemove ? Visibility.Visible : Visibility.Collapsed;
        closeButton.IsEnabled = true;
        actions.Visibility = Visibility.Visible;
        RevealActions();
    }

    internal void Finish(string heading, string detail)
    {
        finished = true;
        ShowAction(heading, "Close", detail, false);
        primary.IsDefault = true;
    }

    internal void FinishSuccess(Operation selected)
    {
        if (selected == Operation.Uninstall)
        {
            Finish("CordPlus removed", "The original Discord app has been restored.");
            return;
        }

        string title = "CordPlus installed";
        if (selected == Operation.Reinstall)
            title = "CordPlus reinstalled";
        if (selected == Operation.Update)
            title = "CordPlus updated";
        Finish(title, "Open CordPlus → Plugins in Discord settings to manage your plugins.");
    }
}
