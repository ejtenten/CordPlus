using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

internal sealed partial class Phoenix
{
    // Read the helper name embedded by CP_VERSION in the active client.
    // Other Phoenix folders and leftover helpers may have different versions.
    // This metadata is only for the button, never for image verification.
    Version ReadCordPlusVersion()
    {
        using (var file = File.OpenRead(Client))
        using (var reader = new BinaryReader(file))
        {
            if (file.Length < 0x328) return null;
            file.Position = 0x310;
            if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != ".cplus\0\0") return null;
            file.Position = 0x320;
            int size = reader.ReadInt32();
            long start = reader.ReadUInt32();
            if (size <= 0 || size > 1024 * 1024 || start < 0x400 || start + size > file.Length)
                return null;
            file.Position = start;
            byte[] data = reader.ReadBytes(size);
            var labels = Regex.Matches(Encoding.Unicode.GetString(data), @"\\CordPlus\\Update-([0-9.]{3,23})\.exe\0");
            // Older clients may only have the version shown in the settings footer.
            if (labels.Count == 0)
                labels = Regex.Matches(Encoding.ASCII.GetString(data), @"CordPlus ([0-9.]{3,23})\0");
            Version found = null;
            foreach (Match match in labels)
            {
                Version v;
                if (!Version.TryParse(match.Groups[1].Value, out v) || v.Major > 65535 ||
                    v.Minor > 65535 || v.Build > 65535 || v.Revision > 65535) return null;
                v = new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
                if (found != null && found != v) return null;
                found = v;
            }
            return found;
        }
    }

    // Identify a previous CordPlus layout for manual replacement only.
    // The existing executable is never a source of code for the new image.
    bool MatchesCordPlusBackup()
    {
        using (var client = new BinaryReader(File.OpenRead(Client)))
        using (var backup = new BinaryReader(File.OpenRead(Original)))
        {
            byte[] image = client.ReadBytes(0x400), stock = backup.ReadBytes(0x400);
            if (image.Length != 0x400 || stock.Length != 0x400) return false;
            int sections = BitConverter.ToUInt16(image, 0x7e);
            int end = BitConverter.ToInt32(stock, 0x120);
            if ((sections != 12 && sections != 13) || end < 0x400 ||
                System.Text.Encoding.ASCII.GetString(image, 0x310, 8) != ".cplus\0\0" ||
                System.Text.Encoding.ASCII.GetString(image, 0x338, 8) != ".cpview\0" ||
                BitConverter.ToInt32(image, 0x31c) != BitConverter.ToInt32(stock, 0xc8) ||
                BitConverter.ToInt32(image, 0x324) != end) return false;
            long size = BitConverter.ToUInt32(image, 0x320);
            if (sections == 13)
            {
                if (System.Text.Encoding.ASCII.GetString(image, 0x360, 8) != ".cpmeta\0" ||
                    BitConverter.ToUInt32(image, 0x374) != end + size) return false;
                size += BitConverter.ToUInt32(image, 0x370);
            }
            if (size == 0 || end + size != client.BaseStream.Length) return false;

            // Compare all original section descriptors and the build identity.
            // Only the fields changed by the CordPlus writers can differ.
            for (int i = 0; i < 0x310; ++i)
            {
                if ((i >= 0x7e && i < 0x80) || (i >= 0x94 && i < 0xa0) ||
                    (i >= 0xc8 && i < 0xcc) || (i >= 0xd0 && i < 0xd4) ||
                    (i >= 0x120 && i < 0x128)) continue;
                if (image[i] != stock[i]) return false;
            }
            return true;
        }
    }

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
