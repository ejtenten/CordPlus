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
    internal const int Limit = 1024 * 1024;
    internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    [DataMember] internal string Code;
    [DataMember] internal string Source;
    [DataMember] internal bool Enabled;
    [DataMember] internal bool Favorite;
    [DataMember] internal Dictionary<string, bool> Settings;
    [DataMember(EmitDefaultValue=false)] internal Dictionary<string, string> Storage;
    [DataMember(EmitDefaultValue=false)] internal Dictionary<string, int> Numbers;
    [DataMember(EmitDefaultValue=false)] internal Dictionary<string,string> Fields;
    [DataMember(EmitDefaultValue=false)] internal List<PluginControl> Controls;
    internal string[] Domains = new string[0];
    internal string Id, Name, Author, Version, Description, Permissions;
    internal readonly Dictionary<string, string> Labels = new Dictionary<string, string>();
    internal readonly Dictionary<string, int[]> Ranges = new Dictionary<string, int[]>();
    internal string[] Grants;
    internal bool UpdateOnly { get { return Grants.Length == 0; } }
    internal bool Allows(string name) { return Array.IndexOf(Grants, name) >= 0; }
    internal bool UsesLinks { get { return Allows("links.removeParams") || Allows("links.inspect"); } }

    internal static readonly Dictionary<string,string> Access = new Dictionary<string,string> {
        {"ui.notifications", "Show notifications and dialogs labelled with this plugin's name."},
        {"ui.integrate", "Add controls alongside visible Discord elements and receive their IDs on click."},
        {"ui.modify", "Change message colors and hide quick reactions, Delete or More on the message toolbar."},
        {"client.navigation", "Read the selected channel and server identifiers."},
        {"client.messages", "Read visible messages and edits in the currently open conversation."},
        {"client.builtins", "Read which built-in CordPlus plugins are enabled and available."},
        {"client.changes", "Receive message and channel IDs when the local cache processes edits or deletions."},
        {"client.voice", "Read voice connection changes."},
        {"client.profiles", "Receive the identifier of an opened user profile."},
        {"client.theme", "Read changes to the Discord theme."},
        {"commands", "Register local slash commands and receive arguments you enter."},
        {"shortcuts", "Run actions on declared key combinations while Discord is focused."},
        {"network", "Send HTTPS GET requests to the listed domains. Data available to this plugin can leave your device."},
        {"links.removeParams", "Read domains and parameter names in outgoing links and remove parameters."},
        {"links.inspect", "Read domains and parameter names in outgoing links without changing them."},
        {"ui.panel", "Show text, lists, tables and progress bars in this plugin's settings."},
        {"ui.actions", "Add buttons in this plugin's panel and respond to clicks."},
        {"storage.local", "Save up to 256 values in this plugin's local record."},
        {"timers", "Run a periodic callback while the plugin is on, at most once a second."},
        {"client.info", "Read the CordPlus version and elapsed session time."},
        {"client.window", "Know when Discord is focused, in the background or minimized."},
        {"client.pluginCount", "Read the number of enabled community plugins, without their names."}
    };

    void CheckAccess() {
        Grants = Permissions.Split(',');
        var seen = new HashSet<string>();
        foreach (var name in Grants)
            if (!Access.ContainsKey(name) || !seen.Add(name))
                throw new InvalidDataException("Unknown or duplicate permission.");
        if (Allows("ui.actions") && !Allows("ui.panel"))
            throw new InvalidDataException("Buttons require ui.panel.");
        if (Allows("links.inspect") && Allows("links.removeParams"))
            throw new InvalidDataException("Choose one link permission.");
        if (Allows("network") != (Domains.Length != 0))
            throw new InvalidDataException("Network access requires @domains and network together.");
        if (Allows("storage.local")) Storage = new Dictionary<string,string>();
    }

    static string Require(Dictionary<string,string> data, string key, string pattern) {
        string value;
        if (!data.TryGetValue(key, out value) || !Regex.IsMatch(value, @"\A(?:" + pattern + @")\z"))
            throw new InvalidDataException("Missing or invalid @" + key + ".");
        data.Remove(key);
        return value;
    }

    internal static CommunityPlugin Parse(string code, string source) {
        return ReadHeader(code, source, false);
    }

    static CommunityPlugin ReadHeader(string code, string source, bool identityOnly) {
        if (String.IsNullOrEmpty(code) || Utf8.GetByteCount(code) > Limit || code.IndexOf('\0') >= 0)
            throw new InvalidDataException("Expected a UTF-8 plugin up to 1 MiB.");
        var plugin = new CommunityPlugin { Code = code, Source = source, Settings = new Dictionary<string,bool>() };
        var fields = new Dictionary<string,string>();
        using (var reader = new StringReader(code.TrimStart('\uFEFF'))) {
            string line;
            while ((line = reader.ReadLine()) != null && line.StartsWith("// @", StringComparison.Ordinal)) {
                string[] parts = line.Substring(4).Split(new[]{' '}, 2);
                if (identityOnly && parts[0] != "id" && parts[0] != "name" && parts[0] != "author" &&
                    parts[0] != "version" && parts[0] != "description") continue;
                if (parts.Length == 2 && parts[0] == "permissions" && parts[1].Length <= 512) {
                    fields.Add(parts[0],parts[1]);
                    continue;
                }
                if (parts.Length != 2 || !Regex.IsMatch(parts[1], @"\A[\p{L}\p{N}\p{P}\p{Sm} ]{1,160}\z"))
                    throw new InvalidDataException("Invalid plugin header.");
                if (parts[0] == "range") {
                    var range = Regex.Match(parts[1], @"\A([a-z][a-z0-9_]{0,30}) ([0-9]{1,5}) ([0-9]{1,5}) ([0-9]{1,5}) (.{1,55})\z");
                    if (!range.Success || plugin.Labels.Count >= 64) throw new InvalidDataException("Invalid range.");
                    string key = range.Groups[1].Value;
                    int min = int.Parse(range.Groups[2].Value), max = int.Parse(range.Groups[3].Value);
                    int initial = int.Parse(range.Groups[4].Value);
                    if (min >= max || initial < min || initial > max) throw new InvalidDataException("Invalid range.");
                    if (plugin.Numbers == null) plugin.Numbers = new Dictionary<string,int>();
                    plugin.Numbers.Add(key,initial);
                    plugin.Ranges.Add(key,new[]{min,max});
                    plugin.Labels.Add(key,range.Groups[5].Value);
                } else if (parts[0] == "setting") {
                    var setting = Regex.Match(parts[1], @"\A([a-z][a-z0-9_]{0,30}) (true|false) (.{1,55})\z");
                    if (!setting.Success || plugin.Labels.Count >= 64) throw new InvalidDataException("Invalid setting.");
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
        if (identityOnly) {
            plugin.Grants = new string[0];
        } else {
            plugin.Permissions = Require(fields, "permissions", @"[a-zA-Z.,]+");
            if (fields.ContainsKey("domains")) {
                plugin.Domains = Require(fields, "domains", "[a-z0-9.,-]+").Split(',');
                if (plugin.Domains.Length > 8) throw new InvalidDataException("Too many domains.");
                foreach (string domain in plugin.Domains)
                    if (!Regex.IsMatch(domain, @"\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}\z"))
                        throw new InvalidDataException("Expected exact HTTPS domain names.");
            }
            plugin.CheckAccess();
        }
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
                if (file.Length > Limit) throw new InvalidDataException("The file exceeds 1 MiB.");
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
            if (file.Length > 32 * 1024 * 1024) throw new InvalidDataException();
            var data = (CommunityPlugin)new DataContractJsonSerializer(typeof(CommunityPlugin)).ReadObject(file);
            CommunityPlugin p;
            try {
                p = Parse(data.Code, data.Source);
            } catch (InvalidDataException) {
                // Installed copies can outlive their header format. Keep the identity
                // for update checks only. Imports and downloads always use strict Parse.
                p = ReadHeader(data.Code, data.Source, true);
                p.Settings = data.Settings;
                p.Numbers = data.Numbers;
                p.Storage = data.Storage;
            }
            if (p.FileName(Path.GetDirectoryName(path)) != path) throw new InvalidDataException();
            p.Enabled = data.Enabled;
            p.Favorite = data.Favorite;
            if (!p.UpdateOnly) p.Restore(data);
            return p;
        }
    }

    internal void Restore(CommunityPlugin old) {
        if (old.Fields != null) {
            Fields = new Dictionary<string,string>();
            foreach (var item in old.Fields) {
                PluginControl.ValidateField(item.Key, item.Value);
                Fields.Add(item.Key,item.Value);
            }
            if (Fields.Count > 64) throw new InvalidDataException();
        }
        if (old.Controls != null && Code == old.Code) {
            PluginControl.CheckSettings(this,old.Controls);
            Controls = old.Controls;
        }
        if (old.Settings != null)
            foreach (var pair in old.Settings)
                if (Settings.ContainsKey(pair.Key)) Settings[pair.Key] = pair.Value;
        if (old.Numbers != null)
            foreach (var pair in old.Numbers) {
                int[] range;
                if (Ranges.TryGetValue(pair.Key, out range) && pair.Value >= range[0] && pair.Value <= range[1])
                    Numbers[pair.Key] = pair.Value;
            }
        if (Storage != null && old.Storage != null && Source == old.Source) {
            if (old.Storage.Count > 256) throw new InvalidDataException("Storage limit exceeded.");
            Storage.Clear();
            foreach (var pair in old.Storage) {
                PluginFrame.ValidateValue(pair.Key,pair.Value);
                Storage.Add(pair.Key,pair.Value);
            }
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
