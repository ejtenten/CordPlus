using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Reflection;

[assembly:AssemblyTitle("Uninstall CordPlus")]

internal static class Remove
{
    [STAThread]
    static int Main(string[] args)
    {
        bool confirmed = args.Length == 1 && args[0] == "--confirmed";
        if (args.Length != 0 && !confirmed)
            return 2;
        const string title = "Uninstall CordPlus";
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture =
            System.Globalization.CultureInfo.GetCultureInfo("en-US");
        Application.EnableVisualStyles();
        bool first;
        using (var guard = new Mutex(true, Phoenix.InstallerMutex, out first))
        {
            if (!first)
            {
                MessageBox.Show("Close the other CordPlus window first.", title);
                return 1;
            }
            var client = Phoenix.CurrentUser();
            bool closed = false, restored = false;
            try
            {
                if (!confirmed &&
                    MessageBox.Show(
                        "Remove CordPlus and your plugin settings?\nSave your work first. Discord will restart.",
                        title,
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return 0;
                if (!client.Installed())
                    throw new IOException("Could not verify the CordPlus installation.");
                client.Change(false,
                    () =>
                    {
                        client.Close();
                        closed = true;
                    });
                restored = true;
                client.Launch();
                closed = false;
                client.CleanRemoval();
                if (!client.Started())
                    throw new IOException("Check whether Discord started.");
                return 0;
            }
            catch (Exception ex)
            {
                if (closed && !client.Running())
                {
                    try
                    {
                        client.Inspect();
                        client.Launch();
                    }
                    catch (Exception)
                    {
                    }
                }
                MessageBox.Show((restored ? "Discord has been restored. " : "") + ex.Message,
                    title,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return 1;
            }
        }
    }
}
