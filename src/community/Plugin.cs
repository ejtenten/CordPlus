using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

[DataContract]
internal sealed class CommunityPlugin
{
    const int Limit = 65536;
    internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    [DataMember] internal string Code;
    [DataMember] internal string Source;
    [DataMember] internal bool Enabled;
    [DataMember] internal bool Favorite;
    [DataMember] internal Dictionary<string, bool> Settings;
    internal string Id, Name, Author, Version, Description;
    internal readonly Dictionary<string, string> Labels = new Dictionary<string, string>();

    static string Require(Dictionary<string,string> data, string key, string pattern) {
        string value;
        if (!data.TryGetValue(key, out value) || !Regex.IsMatch(value, @"\A(?:" + pattern + @")\z"))
            throw new InvalidDataException("Missing or invalid @" + key + ".");
        data.Remove(key);
        return value;
    }

    internal static CommunityPlugin Parse(string code, string source) {
        if (String.IsNullOrEmpty(code) || Utf8.GetByteCount(code) > Limit || code.IndexOf('\0') >= 0)
            throw new InvalidDataException("Expected a UTF-8 plugin up to 64 KB.");
        var plugin = new CommunityPlugin { Code = code, Source = source, Settings = new Dictionary<string,bool>() };
        var fields = new Dictionary<string,string>();
        using (var reader = new StringReader(code.TrimStart('\uFEFF'))) {
            string line;
            while ((line = reader.ReadLine()) != null && line.StartsWith("// @", StringComparison.Ordinal)) {
                string[] parts = line.Substring(4).Split(new[]{' '}, 2);
                if (parts.Length != 2 || !Regex.IsMatch(parts[1], @"\A[\p{L}\p{N}\p{P}\p{Sm} ]{1,160}\z"))
                    throw new InvalidDataException("Invalid plugin header.");
                if (parts[0] == "setting") {
                    var setting = Regex.Match(parts[1], @"\A([a-z][a-z0-9_]{0,30}) (true|false) (.{1,55})\z");
                    if (!setting.Success || plugin.Labels.Count >= 8) throw new InvalidDataException("Invalid setting.");
                    string key = setting.Groups[1].Value;
                    plugin.Settings.Add(key, setting.Groups[2].Value == "true");
                    plugin.Labels.Add(key, setting.Groups[3].Value);
                } else fields.Add(parts[0], parts[1]);
            }
        }
        plugin.Id = Require(fields, "id", "[a-z][a-z0-9_]{1,39}");
        plugin.Name = Require(fields, "name", @"[\p{L}\p{N}][\p{L}\p{N} ._-]{0,35}");
        plugin.Author = Require(fields, "author", @".{1,40}");
        plugin.Version = Require(fields, "version", @"[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}");
        plugin.Description = Require(fields, "description", @".{1,150}");
        Require(fields, "api", "1");
        Require(fields, "permissions", @"links\.removeParams");
        if (fields.Count != 0 || Utf8.GetByteCount(plugin.Name) >= 64 || Utf8.GetByteCount(plugin.Description) >= 192)
            throw new InvalidDataException("Unknown header field or plugin text too long.");
        return plugin;
    }

    internal static async Task<byte[]> Download(string source) {
        Uri uri;
        if (!Uri.TryCreate(source, UriKind.Absolute, out uri) || uri.Scheme != "https" ||
            uri.IsLoopback || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
            uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains(".") || source.Length > 2048)
            throw new InvalidDataException("Enter a direct HTTPS URL.");
        using (var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false,
                UseDefaultCredentials = false })
        using (var client = new HttpClient(handler) { MaxResponseContentBufferSize = Limit,
                Timeout = TimeSpan.FromSeconds(10) })
        using (var response = await client.GetAsync(uri)) {
            if (response.StatusCode != HttpStatusCode.OK) throw new IOException("Use a direct raw file link.");
            return await response.Content.ReadAsByteArrayAsync();
        }
    }

    internal static async Task<CommunityPlugin> Import(string source, bool local) {
        byte[] bytes;
        if (local) {
            if (!Path.IsPathRooted(source) || source.StartsWith(@"\\") ||
                !source.EndsWith(".plugin.js", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a local .plugin.js file.");
            Phoenix.Regular(source);
            using (var file = File.OpenRead(source)) {
                if (file.Length > Limit) throw new InvalidDataException("The file exceeds 64 KB.");
                bytes = new BinaryReader(file).ReadBytes(Limit);
            }
        } else {
            bytes = await Download(source);
        }
        return Parse(Utf8.GetString(bytes), source);
    }

    internal string FileName(string dir) { return Path.Combine(dir, "cordplus-community-" + Id + ".json"); }

    internal static CommunityPlugin Load(string path) {
        Phoenix.Regular(path);
        using (var file = File.OpenRead(path)) {
            if (file.Length > 512 * 1024) throw new InvalidDataException();
            var data = (CommunityPlugin)new DataContractJsonSerializer(typeof(CommunityPlugin)).ReadObject(file);
            var p = Parse(data.Code, data.Source);
            if (p.FileName(Path.GetDirectoryName(path)) != path) throw new InvalidDataException();
            p.Enabled = data.Enabled;
            p.Favorite = data.Favorite;
            foreach (var pair in data.Settings)
                if (p.Labels.ContainsKey(pair.Key)) p.Settings[pair.Key] = pair.Value;
            return p;
        }
    }

    internal void Save(string dir, bool replace) {
        Phoenix.Regular(dir);
        string path = FileName(dir), tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
        try {
            using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                new DataContractJsonSerializer(typeof(CommunityPlugin)).WriteObject(file, this);
                file.Flush(true);
            }
            if (replace) {
                Phoenix.Regular(path);
                File.Replace(tmp, path, null);
            } else File.Move(tmp, path);
        } finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
