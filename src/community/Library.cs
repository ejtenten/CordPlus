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
    [DataMember] public string domains { get; set; }
    [DataMember] public string permissions { get; set; }
    internal CommunityPlugin bundled;

    internal static LibraryItem Example() {
        using (var stream = typeof(LibraryItem).Assembly.GetManifestResourceStream("CordPlus.ClearLinks"))
        using (var reader = new StreamReader(stream, CommunityPlugin.Utf8)) {
            var p = CommunityPlugin.Parse(reader.ReadToEnd(), "CordPlus example");
            return new LibraryItem { id = p.Id, name = p.Name, author = p.Author,
                description = p.Description, version = p.Version, permissions = p.Permissions, bundled = p };
        }
    }

    internal static LibraryItem[] Parse(byte[] data) {
        using (var stream = new MemoryStream(data)) {
            var entries = (LibraryItem[])new DataContractJsonSerializer(typeof(LibraryItem[])).ReadObject(stream);
            if (entries == null || entries.Length > 128) throw new InvalidDataException();
            var ids = new HashSet<string>();
            foreach (var e in entries) {
                if (!ids.Add(e.id) || !Regex.IsMatch(e.path, @"\A[a-z0-9-]+/[A-Za-z0-9_-]+\.plugin\.js\z") ||
                    !Regex.IsMatch(e.sha256, @"\A[0-9a-f]{64}\z")) throw new InvalidDataException();
                string[] fields = {e.id, e.name, e.author, e.description, e.version, e.permissions};
                foreach (var value in fields)
                    if (value == null || value.IndexOfAny(new[]{'\n','\r'}) >= 0) throw new InvalidDataException();
                if (e.domains != null && !Regex.IsMatch(e.domains,@"\A[a-z0-9.,-]+\z")) throw new InvalidDataException();
                CommunityPlugin.Parse("// @id " + e.id + "\n// @name " + e.name + "\n// @author " + e.author +
                    "\n// @description " + e.description + "\n// @version " + e.version +
                    "\n// @permissions " + e.permissions + (e.domains == null ? "" : "\n// @domains " + e.domains), Root + e.path);
            }
            return entries;
        }
    }

    internal CommunityPlugin Verify(byte[] data) {
        using (var hash = SHA256.Create())
            if (BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "").ToLowerInvariant() != sha256)
                throw new InvalidDataException("The file changed. Refresh the library.");
        var p = CommunityPlugin.Parse(CommunityPlugin.Utf8.GetString(data), Root + path);
        if (p.Id != id || p.Name != name || p.Version != version || p.Description != description ||
            p.Author != author || p.Permissions != permissions || String.Join(",",p.Domains) != (domains ?? ""))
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
            MaxResponseContentBufferSize = CommunityPlugin.Limit
        };
    }

    string[] pageKeys = new string[0];
    LibraryItem[][] pages = new LibraryItem[0][];
    bool legacy;

    internal async Task<LibraryItem[]> Check() {
        using (var request = new HttpRequestMessage(HttpMethod.Get,"catalog-index.json")) {
            if (!legacy && tag != null) request.Headers.IfNoneMatch.Add(tag);
            using (var response = await http.SendAsync(request).ConfigureAwait(false)) {
                if (response.StatusCode == HttpStatusCode.NotFound && (legacy || cached == null))
                    return await Classic().ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotModified && cached != null && !legacy) return cached;
                if (response.StatusCode != HttpStatusCode.OK) throw new IOException("Catalog unavailable.");
                string[] keys;
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    keys = (string[])new DataContractJsonSerializer(typeof(string[])).ReadObject(input);
                if (keys == null || keys.Length > 32) throw new InvalidDataException();
                var result = new List<LibraryItem>();
                var ids = new HashSet<string>();
                var next = new LibraryItem[keys.Length][];
                for (int i = 0; i < keys.Length; i++) {
                    if (i < pageKeys.Length && keys[i] == pageKeys[i]) next[i] = pages[i];
                    else {
                        byte[] bytes = await http.GetByteArrayAsync("catalog-" + (i+1).ToString("00") + ".json").ConfigureAwait(false);
                        using (var hash = SHA256.Create())
                            if (BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant() != keys[i])
                                throw new InvalidDataException("Catalog page changed.");
                        next[i] = LibraryItem.Parse(bytes);
                    }
                    if (next[i].Length > 32) throw new InvalidDataException();
                    foreach (var item in next[i]) {
                        if (!ids.Add(item.id)) throw new InvalidDataException();
                        result.Add(item);
                    }
                }
                pageKeys = keys;
                pages = next;
                legacy = false;
                tag = response.Headers.ETag;
                cached = result.ToArray();
                return cached;
            }
        }
    }

    async Task<LibraryItem[]> Classic() {
        legacy = true;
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
