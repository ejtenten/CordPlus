using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

// Only bounded data crosses the worker boundary. No XAML, type names, paths or executable UI.
[DataContract]
internal sealed class PluginControl {
    [DataMember] public string type { get; set; }
    [DataMember] public string key { get; set; }
    [DataMember] public string label { get; set; }
    [DataMember] public string value { get; set; }
    [DataMember] public string tab { get; set; }
    [DataMember] public string section { get; set; }
    [DataMember] public string icon { get; set; }
    [DataMember] public string placement { get; set; }
    [DataMember] public int serial { get; set; }
    [DataMember] public int priority { get; set; }
    [DataMember] public bool hidden { get; set; }
    [DataMember] public string color { get; set; }
    [DataMember] public string stripe { get; set; }
    [DataMember] public bool hideQuickReactions { get; set; }
    [DataMember] public bool hideDelete { get; set; }
    [DataMember] public bool hideMore { get; set; }
    [DataMember] public int progress { get; set; }
    [DataMember] public int min { get; set; }
    [DataMember] public int max { get; set; }
    [DataMember] public string[] options { get; set; }
    [DataMember] public string[][] rows { get; set; }

    static void Check(bool ok) {
        if (!ok) throw new InvalidDataException("Invalid plugin control.");
    }
    static bool Plain(string text, int length) {
        return text != null && text.Length <= length && !Regex.IsMatch(text, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]");
    }
    internal static void ValidateField(string key, string value) {
        Check(key != null && Regex.IsMatch(key, @"\A[a-z][a-z0-9_]{0,30}\z") && Plain(value,1024));
    }
    internal bool Accepts(string v) {
        if (!Plain(v,1024)) return false;
        int n;
        switch (type) {
            case "toggle": return v == "true" || v == "false";
            case "color": return Regex.IsMatch(v,@"\A#[0-9a-fA-F]{6}\z");
            case "slider": return int.TryParse(v,out n) && n >= min && n <= max;
            case "select": return options != null && Array.IndexOf(options,v) >= 0;
            default: return type == "text";
        }
    }

    internal static void CheckSettings(CommunityPlugin p, List<PluginControl> items) {
        Check(p.Labels.Count + items.Count <= 64);
        var keys = new HashSet<string>(p.Labels.Keys);
        foreach (var item in items) {
            Check(item != null && keys.Add(item.key) && Plain(item.label,80) && Plain(item.tab ?? "",40)
                && Plain(item.section ?? "",60) && item.rows == null && (item.options == null || item.options.Length <= 64));
            ValidateField(item.key,item.value);
            if (item.options != null) foreach (string option in item.options) Check(Plain(option,80));
            switch (item.type) {
                case "text": break;
                case "select": Check(item.options != null && Array.IndexOf(item.options,item.value) >= 0); break;
                case "color": Check(Regex.IsMatch(item.value,@"\A#[0-9a-fA-F]{6}\z")); break;
                case "toggle": Check(item.value == "true" || item.value == "false"); break;
                case "slider":
                    int n;
                    Check(int.TryParse(item.value,out n) && item.min >= -1000000 && item.max <= 1000000 &&
                        item.min < item.max && n >= item.min && n <= item.max);
                    break;
                default: throw new InvalidDataException("Unsupported setting type.");
            }
        }
    }

    internal static PluginControl Read(string json) {
        Check(json.Length <= 32768);
        using (var stream = new MemoryStream(CommunityPlugin.Utf8.GetBytes(json))) {
            var item = (PluginControl)new DataContractJsonSerializer(typeof(PluginControl)).ReadObject(stream);
            Check(item != null && Plain(item.icon ?? "",16) && Plain(item.label ?? "",120));
            return item;
        }
    }
    internal void CheckRow() {
        Check(type == "list" || type == "table" || type == "section" || type == "text" || type == "progress");
        Check(Plain(tab ?? "",40) && Plain(label ?? "",120));
        if (type == "progress")
            Check(progress >= 0 && progress <= 100 && color != null && Regex.IsMatch(color,@"\A#[0-9a-fA-F]{6}\z"));
        if (type == "list") {
            Check(options != null && options.Length <= 64);
            foreach (string s in options) Check(Plain(s,160));
        }
        if (type == "table") {
            Check(rows != null && rows.Length <= 32);
            foreach (var row in rows) {
                Check(row != null && row.Length >= 1 && row.Length <= 8);
                foreach (string s in row) Check(Plain(s,120));
            }
        }
    }
    internal void CheckBinding(CommunityPlugin p) {
        if (placement == "messageStyle") {
            Check(type == "patch" && p.Allows("ui.modify") &&
                (color == null || Regex.IsMatch(color,@"\A#[0-9a-fA-F]{6}\z")) &&
                (stripe == null || Regex.IsMatch(stripe,@"\A#[0-9a-fA-F]{6}\z")));
            CheckTarget();
            return;
        }
        Check(Plain(label,48) && label.Length > 0);
        if (placement == "command")
            Check(p.Allows("commands") && key != null && Regex.IsMatch(key,@"\A[a-z][a-z0-9_-]{0,30}\z"));
        else if (placement == "shortcut")
            Check(p.Allows("shortcuts") && Regex.IsMatch(label,@"\A(Ctrl|Alt)(\+Shift)?\+[A-Z0-9]\z"));
        else {
            Check(p.Allows("ui.integrate") && placement != null &&
                Regex.IsMatch(placement,@"\A(chat|messageMenu|userMenu|profile|channels|members|sidebar|header|message|direct|author|settings)\z"));
            Check(type == null || (type == "badge" && (placement == "members" || placement == "profile" ||
                placement == "direct" || placement == "author")));
            CheckTarget();
            Check(CommunityPlugin.Utf8.GetByteCount(Caption) <= 104);
        }
    }
    void CheckTarget() {
        ulong target;
        Check(value == null || (NativeActions.Placement(placement) != 0 && placement != "settings" &&
            NativeActions.Placement(placement) != 2048 &&
            ulong.TryParse(value,out target) && target != 0 && target.ToString() == value));
        Check(priority >= -1000 && priority <= 1000);
    }
    internal void CheckRequest(CommunityPlugin p) {
        if (type == "get") {
            int id;
            Check(p.Allows("network") && int.TryParse(key,out id) && id > 0 && Plain(value,2048));
        } else Check(p.Allows("ui.notifications") && (type == "toast" || type == "dialog") && Plain(value,360));
    }
    internal string Caption {
        get {
            switch(icon) {
                case "star": return "★  " + label;
                case "play": return "▶  " + label;
                case "pause": return "Ⅱ  " + label;
                case "add": return "+  " + label;
                case "check": return "✓  " + label;
                case "settings": return "⚙  " + label;
                default: return label;
            }
        }
    }
}
