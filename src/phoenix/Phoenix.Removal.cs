using System;
using System.Collections.Generic;
using System.IO;

internal sealed partial class Phoenix
{
    // Uninstall is independent of the launcher's next target. Never feed an
    // inactive folder back to installation, migration or process startup.
    string removalHash;

    string InspectForRemoval()
    {
        // Only the active installer has a pinned source. Recheck that exact
        // file and its original, including after the client exits.
        if (setupSource != null) return CheckSetupSource();
        Regular(Root);
        Regular(Path.GetDirectoryName(Client));
        Regular(Client);
        string current = Hash(Client);
        if (!File.Exists(Original) && !Array.Exists(profiles, p => p.Recognizes(current)) &&
            !(profiles == Bundled && Array.Exists(PhoenixCatalog.Retired, p => p.Recognizes(current))))
            return null; // unmodified or unknown client with no CordPlus backup
        return VerifyImage(current, true);
    }

    internal List<Phoenix> FindInstallations()
    {
        var matches = new List<Phoenix>();
        if (setupSource == null && !Directory.Exists(Root)) return matches;
        Regular(Root);
        foreach (string dir in Directory.EnumerateDirectories(Root, "phoenix-*"))
        {
            Version number;
            if (!TryFolderVersion(dir, out number)) continue;
            if (setupSource != null && number == ClientVersion) continue;
            Regular(dir);
            var item = new Phoenix(Root, profiles, number);
            if (!File.Exists(item.Client)) continue;
            string hash = item.InspectForRemoval();
            if (hash == null || hash == item.Profile.Original) continue;
            item.removalHash = hash;
            matches.Add(item);
        }
        // Reuse the inspected instance for the active folder. A new Phoenix
        // instance would lose the verified identity of a local build.
        if (setupSource != null)
        {
            removalHash = InspectForRemoval();
            if (removalHash != Profile.Original) matches.Add(this);
        }
        return matches;
    }

    // Verify every pair before closing anything. Recheck after closing and
    // restore only from the same directory, even if the launcher switched.
    internal void RestoreInstallations(Action<Phoenix> close)
    {
        var items = FindInstallations();
        foreach (var item in items) close(item);
        foreach (var item in items)
        {
            if (item.InspectForRemoval() != item.removalHash || item.Running())
                throw new PhoenixChangedException(item.ClientVersion);
            File.Replace(item.Original, item.Client, null);
            if (Hash(item.Client) != item.Profile.Original)
                throw new IOException("The installed files failed verification.");
            if (item == this)
            {
                reinstallSource = setupSource = null;
                SetupVersion = null;
                installed = false;
            }
        }
    }
}
