using System;
using System.Threading.Tasks;
using System.Windows;

internal sealed partial class Installer : Window
{
    readonly Phoenix phoenix;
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
            if (finished)
                Close();
            else if (!working)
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
            try
            {
                string fingerprint = await Task.Run(() => phoenix.Inspect());
                if (IsLoaded)
                    Ready(fingerprint);
            }
            catch (Exception ex)
            {
                if (IsLoaded)
                    Finish("Setup unavailable", ex.Message);
            }
        };
    }

    internal void Ready(string fingerprint)
    {
        if (fingerprint == Settings.Original)
            operation = Operation.Install;
        else if (fingerprint == Settings.CordPlus)
            operation = Operation.Reinstall;
        else
            operation = Operation.Update;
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
