using System;
using System.IO;
using System.Reflection;

// Read the actual scanner and embedded maps in the signed release. Never
// load the simulated Phoenix image as an assembly or run the installer.
internal static class ReleaseLayout
{
    static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) return 2;
            string path = "CordPlus-" + Phoenix.Label(Phoenix.VersionNumber).Replace('.', '_') + ".exe";
            byte[] package = File.ReadAllBytes(path);
            ReleasePackage.Verify(package);
            var release = Assembly.Load(package);
            if (release.GetName().Version != Phoenix.VersionNumber)
                throw new InvalidDataException("Release and generated version disagree.");
            var type = release.GetType("PhoenixLayout", true);
            var read = type.GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic);
            var compatible = type.GetProperty("Compatible", BindingFlags.Instance | BindingFlags.NonPublic);
            object layout = read.Invoke(null, new object[] { args[0], Console.Out });
            if (layout == null) Console.WriteLine("Unrecognized Phoenix image format.");
            return layout != null && (bool)compatible.GetValue(layout, null) ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetBaseException().Message);
            return 2;
        }
    }
}
