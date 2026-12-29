using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

[DataContract]
internal sealed class LibraryItem
{
    // Temporary testing channel. Catalog and verified scripts must use the same branch.
    internal const string Branch = "dev";
    internal const string Root = "https://raw.githubusercontent.com/ejtenten/CordPlus/" + Branch + "/community-plugins/";
    [DataMember] public string id, name, author, description, version;
    [DataMember] public string path { get; set; }
    [DataMember] public string sha256 { get; set; }
    [DataMember] public string api { get; set; }
    [DataMember] public string permissions { get; set; }
    internal CommunityPlugin bundled;

    internal static LibraryItem Example() {
        using (var stream = typeof(LibraryItem).Assembly.GetManifestResourceStream("CordPlus.ClearLinks"))
        using (var reader = new StreamReader(stream, CommunityPlugin.Utf8)) {
            var p = CommunityPlugin.Parse(reader.ReadToEnd(), "CordPlus example");
            return new LibraryItem { id = p.Id, name = p.Name, author = p.Author,
                description = p.Description, version = p.Version, bundled = p };
        }
    }

    internal static LibraryItem[] Parse(byte[] data) {
        using (var stream = new MemoryStream(data)) {
            var entries = (LibraryItem[])new DataContractJsonSerializer(typeof(LibraryItem[])).ReadObject(stream);
            if (entries.Length > 128) throw new InvalidDataException();
            var ids = new HashSet<string>();
            foreach (var e in entries) {
                if (!ids.Add(e.id) || !Regex.IsMatch(e.path, @"\A[a-z0-9-]+/[A-Za-z0-9_-]+\.plugin\.js\z") ||
                    !Regex.IsMatch(e.sha256, @"\A[0-9a-f]{64}\z") || e.api != "1" ||
                    e.permissions != "links.removeParams") throw new InvalidDataException();
                string[] fields = {e.id, e.name, e.author, e.description, e.version};
                foreach (var value in fields)
                    if (value == null || value.IndexOfAny(new[]{'\n','\r'}) >= 0) throw new InvalidDataException();
                CommunityPlugin.Parse("// @id " + e.id + "\n// @name " + e.name + "\n// @author " + e.author +
                    "\n// @description " + e.description + "\n// @version " + e.version +
                    "\n// @api 1\n// @permissions links.removeParams", Root + e.path);
            }
            return entries;
        }
    }

    internal CommunityPlugin Verify(byte[] data) {
        using (var hash = SHA256.Create())
            if (BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "").ToLowerInvariant() != sha256)
                throw new InvalidDataException("The file changed. Refresh the library.");
        var p = CommunityPlugin.Parse(CommunityPlugin.Utf8.GetString(data), Root + path);
        if (p.Id != id || p.Name != name || p.Version != version || p.Description != description || p.Author != author)
            throw new InvalidDataException("Plugin does not match the catalog.");
        return p;
    }

    internal bool IsUpdateFor(CommunityPlugin installed) {
        return bundled == null && id == installed.Id && new Version(version) > new Version(installed.Version);
    }
}

// Only catalog metadata is polled. Script downloads require an explicit UI action.
internal sealed class LibraryClient : IDisposable
{
    readonly HttpClient http;
    EntityTagHeaderValue tag;
    LibraryItem[] cached;

    internal LibraryClient(HttpMessageHandler handler = null) {
        http = new HttpClient(handler ?? new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
        }) {
            BaseAddress = new Uri(LibraryItem.Root), Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 65536
        };
    }

    internal async Task<LibraryItem[]> Check() {
        using (var request = new HttpRequestMessage(HttpMethod.Get, "catalog.json")) {
            if (tag != null) request.Headers.IfNoneMatch.Add(tag);
            using (var response = await http.SendAsync(request).ConfigureAwait(false)) {
                if (response.StatusCode == HttpStatusCode.NotModified && cached != null) return cached;
                if (response.StatusCode != HttpStatusCode.OK) throw new IOException("Catalog unavailable.");
                var data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                cached = LibraryItem.Parse(data);
                tag = response.Headers.ETag;
                return cached;
            }
        }
    }

    internal async Task<CommunityPlugin> Fetch(LibraryItem item) {
        using (var response = await http.GetAsync(item.path).ConfigureAwait(false)) {
            if (response.StatusCode != HttpStatusCode.OK) throw new IOException("Plugin unavailable.");
            return item.Verify(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
        }
    }

    public void Dispose() { http.Dispose(); }
}
