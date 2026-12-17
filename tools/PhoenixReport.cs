using System;
using System.IO;

// Standalone read-only check. Deliberately compiled without an installer,
// image writer, process control, signing key, or network client.
internal static class PhoenixReport
{
    static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) return 2;
            using (var file = File.OpenRead(args[0]))
                Console.WriteLine("Phoenix x64, {0} bytes", file.Length);
            var layout = PhoenixLayout.Read(args[0], Console.Out);
            if (layout == null) Console.WriteLine("Unrecognized Phoenix image format.");
            return layout != null && layout.Compatible ? 0 : 1;
        }
        catch (IOException error) { Console.Error.WriteLine(error.Message); }
        catch (UnauthorizedAccessException error) { Console.Error.WriteLine(error.Message); }
        return 2;
    }
}
