using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

internal sealed partial class Phoenix
{
    // Unknown files never qualify on version strings or on isolated matches.
    // Derive the installed digest on a disposable copy, then use the usual
    // staged install / rollback path with that digest pinned.
    PhoenixProfile ResolveProfile(string current)
    {
        string source = File.Exists(Original) ? Original : Client;
        Regular(source);
        using (var input = File.OpenRead(source))
        {
            string original = source == Client ? current : Hash(input);
            if (Array.Exists(profiles, p => p.Recognizes(original)) ||
                Array.Exists(PhoenixCatalog.Retired, p => p.Recognizes(original)))
                throw new UnsupportedPhoenixException(ClientVersion);
            var layout = PhoenixLayout.Read(source);
            if (layout == null || !layout.Compatible || !DiscordPublisher.Verified(source))
                throw new UnsupportedPhoenixException(ClientVersion);
            string installedHash = ExpectedImage(input, layout);
            if (current != original && current != installedHash)
                throw new UnsupportedPhoenixException(ClientVersion);
            return new PhoenixProfile(original, installedHash, file => WriteResolved(file, layout));
        }
    }

    static void WriteResolved(FileStream file, PhoenixLayout layout)
    {
        if (layout.Latest) Settings101989.WriteMapped(file, layout);
        else if (layout.Modern) Settings101652.WriteMapped(file, layout);
        else Settings.WriteMapped(file, layout);
    }

    internal static string ExpectedImage(FileStream source, PhoenixLayout layout)
    {
        string temp = Path.Combine(Path.GetTempPath(), "CordPlus-" + Guid.NewGuid().ToString("N") + ".tmp");
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                   1024 * 1024, FileOptions.DeleteOnClose))
        {
            source.Position = 0;
            source.CopyTo(output);
            WriteResolved(output, layout);
            return Hash(output);
        }
    }
}

// Verify the signature on the stock image, including a renamed backup, using
// the Windows trust provider without UI or network requests.
internal static class DiscordPublisher
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfo
    {
        public int Size;
        public string Path;
        public IntPtr Handle, Subject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        public int Size;
        public IntPtr Policy, Client;
        public int UI, Revocation, Choice;
        public IntPtr File;
        public int StateAction;
        public IntPtr State, URL;
        public int Flags, Context;
        public IntPtr Signature;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

    internal static bool Verified(string path)
    {
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var file = new FileInfo { Size = Marshal.SizeOf(typeof(FileInfo)), Path = path };
        var data = new TrustData {
            Size = Marshal.SizeOf(typeof(TrustData)), UI = 2, Choice = 1, Flags = 0x1000,
            File = Marshal.AllocHGlobal(file.Size)
        };
        try
        {
            Marshal.StructureToPtr(file, data.File, false);
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return false;
            using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                return cert.GetNameInfo(X509NameType.SimpleName, false) == "Discord Inc." &&
                    cert.Subject.Contains("O=Discord Inc.,") && cert.Subject.Contains("SERIALNUMBER=5128862,");
        }
        catch (CryptographicException) { return false; }
        finally
        {
            Marshal.DestroyStructure(data.File, typeof(FileInfo));
            Marshal.FreeHGlobal(data.File);
        }
    }
}
