using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// This broker never grants network capabilities to the AppContainer. A request
// connects directly to the vetted address, with TLS validation against the approved DNS name.
internal static class PluginNetwork {
    static readonly SemaphoreSlim capacity = new SemaphoreSlim(8);
    const int MaxBody = 128 * 1024;

    internal static bool Public(IPAddress address) {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var a = address.GetAddressBytes();
        int x = a[0], y = a[1];
        return x != 0 && x != 10 && x != 127 && x < 224 &&
            !(x == 100 && y >= 64 && y <= 127) && !(x == 169 && y == 254) &&
            !(x == 172 && y >= 16 && y <= 31) && !(x == 192 && (y == 0 || y == 168 || y == 88)) &&
            !(x == 198 && (y == 18 || y == 19 || y == 51)) && !(x == 203 && y == 0) &&
            !address.Equals(IPAddress.Parse("168.63.129.16"));
    }

    internal static Uri Target(CommunityPlugin p, string url) {
        Uri uri;
        if (!p.Allows("network") || !Uri.TryCreate(url,UriKind.Absolute,out uri) ||
            url.IndexOfAny(new[]{'\r','\n','\t','\\'}) >= 0 || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            uri.Fragment.Length != 0 || uri.HostNameType != UriHostNameType.Dns ||
            Array.IndexOf(p.Domains,uri.DnsSafeHost) < 0 || url.Length > 2048)
            throw new InvalidDataException("Unapproved URL.");
        return uri;
    }

    internal static async Task<string> Get(CommunityPlugin p, string url, CancellationToken token) {
        var uri = Target(p,url);
        if (!capacity.Wait(0)) throw new IOException();
        try {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var client = new TcpClient(AddressFamily.InterNetwork))
            using (timeout.Token.Register(client.Close)) {
                timeout.CancelAfter(10000);
                var addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost).ConfigureAwait(false);
                var ip = Array.Find(addresses,Public);
                if (ip == null) throw new IOException();
                timeout.Token.ThrowIfCancellationRequested();
                await client.ConnectAsync(ip,443).ConfigureAwait(false);
                using (var tls = new SslStream(client.GetStream())) {
                    await tls.AuthenticateAsClientAsync(uri.DnsSafeHost,null,SslProtocols.Tls12,true).ConfigureAwait(false);
                    var request = Encoding.ASCII.GetBytes("GET " + uri.PathAndQuery + " HTTP/1.1\r\nHost: " +
                        uri.DnsSafeHost + "\r\nAccept: application/json, text/plain\r\nConnection: close\r\n\r\n");
                    await tls.WriteAsync(request,0,request.Length,timeout.Token).ConfigureAwait(false);
                    return ReadResponse(new BufferedStream(tls));
                }
            }
        } finally { capacity.Release(); }
    }

    static string Line(Stream stream, ref int remaining) {
        var text = new StringBuilder();
        while (--remaining >= 0) {
            int b = stream.ReadByte();
            if (b == 13 && stream.ReadByte() == 10) return text.ToString();
            if (b < 0 || (b < 32 && b != 9)) throw new IOException();
            text.Append((char)b);
        }
        throw new IOException();
    }

    internal static string ReadResponse(Stream stream) {
        int budget = 16384, length = -1;
        string status = Line(stream,ref budget);
        if (!status.StartsWith("HTTP/1.1 200 ") && !status.StartsWith("HTTP/1.0 200 ")) throw new IOException();
        bool chunked = false;
        string header;
        while ((header = Line(stream,ref budget)).Length > 0) {
            int i = header.IndexOf(':');
            if (i <= 0) throw new IOException();
            string value = header.Substring(i+1).Trim();
            switch (header.Substring(0,i).ToLowerInvariant()) {
                case "content-length":
                    if (length != -1 || !int.TryParse(value,out length) || length < 0 || length > MaxBody)
                        throw new IOException();
                    break;
                case "transfer-encoding":
                    if (!value.Equals("chunked",StringComparison.OrdinalIgnoreCase)) throw new IOException();
                    chunked = true;
                    break;
                case "content-encoding": if (value != "identity") throw new IOException(); break;
            }
        }
        if (chunked && length != -1) throw new IOException();
        var body = new MemoryStream();
        var buffer = new byte[8192];
        do {
            if (chunked) {
                length = Convert.ToInt32(Line(stream,ref budget).Split(';')[0],16);
                if (length == 0) break;
                if (length < 0 || length + body.Length > MaxBody) throw new IOException();
            }
            while (length != 0) {
                int count = stream.Read(buffer,0,length < 0 ? buffer.Length : Math.Min(buffer.Length,length));
                if (count == 0 && length < 0) break;
                if (count <= 0 || count + body.Length > MaxBody) throw new IOException();
                body.Write(buffer,0,count);
                if (length > 0) length -= count;
            }
            if (chunked && Line(stream,ref budget) != "") throw new IOException();
        } while (chunked);
        return CommunityPlugin.Utf8.GetString(body.ToArray());
    }
}
