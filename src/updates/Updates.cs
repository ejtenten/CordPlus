using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

// The home page and the installed copy of the installer use the same release feed.
internal static class Updates
{
    internal const string Origin = "https://www.cord.plus";
    internal const string Feed = "/api/version.json";
    const string LegacyDownload = "/downloads/cordplus-installer.exe";
    const int FeedLimit = 16384;

    [DataContract]
    internal sealed class Release
    {
        [DataMember]
        public string version { get; set; }
        [DataMember]
        public string platform { get; set; }
        [DataMember]
        public string architecture { get; set; }
        [DataMember]
        public string discordPhoenix { get; set; }
        [DataMember]
        public string[] discordPhoenixVersions { get; set; }
        [DataMember]
        public string downloadUrl { get; set; }
        [DataMember]
        public int size { get; set; }
        [DataMember]
        public string sha256 { get; set; }
    }

    internal static Version Parse(string label)
    {
        Version v;
        if (label == null || !Regex.IsMatch(label, @"\A[0-9]{1,5}(\.[0-9]{1,5}){1,3}\z") ||
            !Version.TryParse(label, out v) || v.Major > 65535 || v.Minor > 65535 || v.Build > 65535 ||
            v.Revision > 65535)
            return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }

    internal static Release Newer(byte[] json, Version installed, string phoenix = PhoenixCatalog.DefaultVersion,
        string reference = null)
    {
        var release = ReadRelease(json, phoenix, reference);
        return release != null && Parse(release.version) > installed ? release : null;
    }

    static bool Lists(Release release, string version)
    {
        return version != null && (release.discordPhoenix == version ||
            (release.discordPhoenixVersions != null && Array.IndexOf(release.discordPhoenixVersions, version) >= 0));
    }

    internal static bool Supports(Release release, string phoenix, string reference)
    {
        return Lists(release, phoenix) || Lists(release, reference);
    }

    // Automatic notices require explicit support for the client or its verified reference.
    internal static Release ReadRelease(byte[] json, string phoenix = PhoenixCatalog.DefaultVersion, string reference = null)
    {
        var release = ReadMetadata(json);
        return release != null && Supports(release, phoenix, reference) ? release : null;
    }

    internal static Release ReadMetadata(byte[] json)
    {
        if (json == null || json.Length > FeedLimit)
            return null;
        Release info;
        try
        {
            using (var stream = new MemoryStream(json)) info =
                (Release) new DataContractJsonSerializer(typeof(Release)).ReadObject(stream);
        }
        catch (SerializationException)
        {
            return null;
        }
        if (info == null || info.platform != "windows" || info.architecture != "x64" ||
            info.size <= ReleasePackage.SignatureLength ||
            info.size > ReleasePackage.MaxInstaller || !Regex.IsMatch(info.sha256 ?? "", @"\A[a-f0-9]{64}\z"))
            return null;
        Version target = Parse(info.version);
        if (target == null)
            return null;
        // The feed may describe either filename. Neither is used as a request target.
        if (info.downloadUrl == LegacyDownload)
            return info;
        var named = Regex.Match(info.downloadUrl ?? "", @"\A/downloads/CordPlus-([0-9_]{3,23})\.exe\z");
        return named.Success && Parse(named.Groups[1].Value.Replace('_', '.')) == target ? info : null;
    }

    internal static byte[] FetchFeed()
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        using (var client =
                   new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
        {
            client.Timeout = TimeSpan.FromSeconds(5);
            client.MaxResponseContentBufferSize = FeedLimit;
            client.DefaultRequestHeaders.Add("Cache-Control", "no-cache, no-store");
            return client.GetByteArrayAsync(Origin + Feed).GetAwaiter().GetResult();
        }
    }

    internal static Release Check(Phoenix app)
    {
        Phoenix.Regular(app.Data);
        if (!String.Equals(typeof(Updates).Assembly.Location,
                app.Updater(Phoenix.VersionNumber),
                StringComparison.OrdinalIgnoreCase) ||
            !app.Starting() || !app.Installed())
            return null;
        return Check(Phoenix.VersionNumber, FetchFeed, app.Starting, app.ClientVersion.ToString(),
            app.VerifiedReference);
    }

    internal static Release Check(Version current, Func<byte[]> fetchFeed, Func<bool> eligible,
        string phoenix = PhoenixCatalog.DefaultVersion, string reference = null)
    {
        Release release = Newer(fetchFeed(), current, phoenix, reference);
        return release != null && eligible() ? release : null;
    }
}
