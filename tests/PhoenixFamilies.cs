using System;
using System.IO;
using System.Security.Cryptography;

// Diagnostic only. Force the preceding reference for a historical update
// without changing how the production resolver selects its profile.
internal sealed partial class PhoenixLayout
{
    static void Compare(string path, string pair, bool modern, bool latest, bool expected)
    {
        using (var file = File.OpenRead(path))
        using (var reader = new BinaryReader(file))
        using (var sha = SHA256.Create())
        {
            byte[] header = reader.ReadBytes(TextStart);
            int length = Int(header, 0x190);
            if (length <= 0 || length > 512 * 1024 * 1024 || length > file.Length - TextStart)
                throw new InvalidDataException(path);
            var previous = new PhoenixLayout(modern, latest);
            previous.Portable = latest;
            previous.Scan(file, length, sha);
            bool complete = previous.Resolve(file, header, null);
            Console.WriteLine("{0}  {1}, consistent targets: {2}", pair, previous.Summary, complete);
            if (complete != expected) throw new InvalidDataException("Unexpected code compatibility " + pair);
        }
    }

    static void Main(string[] args)
    {
        Compare(args[0], "101321 -> 101652", false, false, false);
        Compare(args[1], "101652 -> 101989", true, false, false);
        Compare(args[2], "101989 -> 102170", true, true, true);
    }
}
