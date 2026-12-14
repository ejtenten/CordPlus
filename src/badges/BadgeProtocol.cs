using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

internal static class BadgeProtocol
{
    internal const int Limit = 4096;
    const string Endpoint = Updates.Origin + "/api/badges.php";
    static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    internal static string Digest(ulong id, long slot)
    {
        byte[] block = new byte[24];
        Encoding.ASCII.GetBytes("CordPlus").CopyTo(block, 0);
        BitConverter.GetBytes(id).CopyTo(block, 8);
        BitConverter.GetBytes(slot).CopyTo(block, 16);
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(block), 0, 16)
            .Replace("-", "")
            .ToLowerInvariant();
    }

    internal struct Entry
    {
        internal ulong Prefix, Suffix;
        internal long Until;
    }

    internal static List<Entry> Parse(string response, long slot, long sent)
    {
        string[] lines = response.Split('\n');
        if (lines[0] != "ok" || lines.Length > Limit + 1)
            throw new InvalidDataException();
        var result = new List<Entry>(lines.Length - 1);
        for (int i = 1; i < lines.Length; i++)
        {
            string[] parts = lines[i].Split(' ');
            long epoch;
            int seconds;
            if (parts.Length != 3 || !long.TryParse(parts[0], NumberStyles.None, Culture, out epoch) ||
                (epoch != slot && epoch != slot - 1) || parts[1].Length != 32 ||
                !int.TryParse(parts[2], NumberStyles.None, Culture, out seconds) || seconds < 1 ||
                seconds > 90)
                throw new InvalidDataException();
            var bytes = new byte[16];
            for (int j = 0; j < bytes.Length; j++)
                bytes[j] = byte.Parse(parts[1].Substring(2 * j, 2), NumberStyles.AllowHexSpecifier, Culture);
            result.Add(new Entry { Prefix = BitConverter.ToUInt64(bytes, 0),
                Suffix = BitConverter.ToUInt64(bytes, 8),
                Until = sent + seconds * 1000L });
        }
        result.Sort((a, b) => a.Prefix.CompareTo(b.Prefix));
        return result;
    }

    internal static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        return new HttpClient(
            handler) { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 256 * 1024 };
    }

    internal static string Exchange(HttpClient client, string body)
    {
        using (var content = new StringContent(body, Encoding.ASCII, "text/plain"))
        using (var response = client.PostAsync(Endpoint, content).GetAwaiter().GetResult())
        {
            if (response.StatusCode != HttpStatusCode.OK)
                throw new InvalidDataException();
            return response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }
    }

    internal static string Request(bool read, string nonce, ulong id, long slot)
    {
        return (read ? "view " : "share ") + nonce + " " + slot.ToString(Culture) + " " + Digest(id, slot);
    }

    internal static void Withdraw(string nonce, Func<string, string> send)
    {
        try
        {
            send("leave " + nonce + " 0 " + new string('0', 32));
        }
        catch (Exception)
        {
        } // Server expiry also covers a crashed client.
    }
}
