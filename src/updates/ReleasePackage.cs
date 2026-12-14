using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

// Only a manually opened, locally signed installer can provision the startup checker.
internal static class ReleasePackage
{
    internal const int MaxInstaller = 32 * 1024 * 1024;
    internal const int SignatureLength = 384;

    internal static void Verify(byte[] file)
    {
        int length = file.Length - SignatureLength;
        if (length < 2 || file.Length > MaxInstaller || file[0] != 'M' || file[1] != 'Z')
            throw new InvalidDataException("Invalid CordPlus package.");
        var signature = new byte[SignatureLength];
        Buffer.BlockCopy(file, length, signature, 0, signature.Length);
        using (var reader = new StreamReader(typeof(ReleasePackage).Assembly.GetManifestResourceStream("CordPlus.ReleaseKey")))
        using (var key = CngKey.Import(Convert.FromBase64String(reader.ReadToEnd()), CngKeyBlobFormat.GenericPublicBlob))
        using (var rsa = new RSACng(key))
        using (var sha = SHA256.Create())
        {
            if (!rsa.VerifyHash(sha.ComputeHash(file, 0, length),
                    signature,
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1))
                throw new InvalidDataException("The CordPlus release signature is invalid.");
        }
    }

    internal static void CheckVersion(string path, Version expected)
    {
        var v = FileVersionInfo.GetVersionInfo(path);
        if (v.ProductName != "CordPlus" ||
            new Version(v.ProductMajorPart, v.ProductMinorPart, v.ProductBuildPart, v.ProductPrivatePart) !=
                expected)
            throw new InvalidDataException("Unexpected CordPlus product or version.");
    }

    internal static void InstallChecker(Phoenix app, string installer)
    {
        byte[] bytes = File.ReadAllBytes(installer);
        Verify(bytes);
        string digest;
        using (var input = new MemoryStream(bytes)) digest = Phoenix.Hash(input);
        Directory.CreateDirectory(app.Data);
        Phoenix.Regular(app.Data);
        string target = app.Updater(Phoenix.VersionNumber);
        string tmp = Path.Combine(app.Data, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            CheckVersion(tmp, Phoenix.VersionNumber);
            if (Phoenix.Hash(tmp) != digest)
                throw new InvalidDataException("Incorrect local copy.");
            if (File.Exists(target))
            {
                Phoenix.Regular(target);
                // A running presence worker keeps the current checker image open.
                if (Phoenix.Hash(target) == digest)
                    return;
                File.Replace(tmp, target, null);
            }
            else
                File.Move(tmp, target);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }
}
