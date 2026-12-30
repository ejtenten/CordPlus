using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

// Treat every reply as hostile, even when the JavaScript wrapper validated it.
// Only inert text, numbers and a bounded private value map can cross this boundary.
internal sealed class PluginFrame
{
    internal sealed class Row {
        internal string Text;
        internal int Progress;
        internal PluginControl Control;
    }
    internal readonly List<Row> Rows = new List<Row>();
    internal readonly List<string> Actions = new List<string>();
    internal Dictionary<string,string> Values;
    internal readonly List<PluginControl> Controls = new List<PluginControl>();
    internal List<PluginControl> Bindings = new List<PluginControl>();
    internal readonly List<PluginControl> Requests = new List<PluginControl>();
    internal int Interval;
    internal string Raw;

    static void Check(bool ok) {
        if (!ok) throw new InvalidDataException("Invalid or unauthorized plugin output.");
    }

    static int Number(string text, int limit) {
        int n;
        Check(int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n <= limit);
        return n;
    }

    static string Plain(string text, int limit) {
        Check(text.Length <= limit && !Regex.IsMatch(text, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]"));
        return text;
    }

    internal static void ValidateValue(string key, string value) {
        Check(key != null && Regex.IsMatch(key, @"\A[a-z][a-z0-9_]{0,30}\z"));
        Check(!String.IsNullOrEmpty(value) && value.Length <= 8193);
        if (value[0] == 's' || value[0] == 'j') Plain(value.Substring(1),8192);
        else if (value[0] == 'n') {
            int number;
            Check(int.TryParse(value.Substring(1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number));
        } else Check(value == "b0" || value == "b1");
    }

    internal static PluginFrame Read(CommunityPlugin plugin, string text,
        Dictionary<string,string> previous = null, List<PluginControl> registered = null) {
        Check(text.Length <= 4 * 1024 * 1024);
        var lines = text.Split('\n');
        Check(lines.Length <= 722 && lines[0].StartsWith("T:", StringComparison.Ordinal));
        var result = new PluginFrame { Values = previous ?? new Dictionary<string,string>(), Raw = text, Interval = Number(lines[0].Substring(2),3600) };
        if (registered != null) result.Bindings = registered;
        Check(result.Interval == 0 || plugin.Allows("timers"));
        HashSet<string> changed = null;
        bool bindingsStarted = false;
        for (int i = 1; i < lines.Length; ++i) {
            var line = lines[i];
            Check(line.Length >= 3 && line[1] == ':');
            string value = line.Substring(2);
            Check(changed == null || line[0] == 'E' || line[0] == 'S');
            switch (line[0]) {
                case 'D':
                    Check(result.Controls.Count < 64);
                    result.Controls.Add(PluginControl.Read(value));
                    break;
                case 'B': {
                    if (value == "[]") {
                        Check(!bindingsStarted);
                        bindingsStarted = true;
                        result.Bindings = new List<PluginControl>();
                        break;
                    }
                    bindingsStarted = true;
                    Check(result.Bindings.Count < 32);
                    var item = PluginControl.Read(value);
                    item.CheckBinding(plugin);
                    if (ReferenceEquals(result.Bindings,registered))
                        result.Bindings = new List<PluginControl>(registered);
                    result.Bindings.Add(item);
                    break;
                }
                case 'Q': {
                    Check(result.Requests.Count < 16);
                    var item = PluginControl.Read(value);
                    item.CheckRequest(plugin);
                    result.Requests.Add(item);
                    break;
                }
                case 'R': {
                    Check(plugin.Allows("ui.panel") && result.Rows.Count < 64);
                    var item = PluginControl.Read(value);
                    item.CheckRow();
                    result.Rows.Add(new Row { Control = item, Progress = -1 });
                    break;
                }
                case 'I':
                    Check(plugin.Allows("ui.actions") && result.Actions.Count < 32);
                    result.Actions.Add(Plain(PluginControl.Read(value).Caption,48));
                    break;
                case 'L':
                case 'P': {
                    Check(plugin.Allows("ui.panel") && result.Rows.Count < 64);
                    int progress = -1;
                    if (line[0] == 'P') {
                        int colon = value.IndexOf(':');
                        Check(colon > 0);
                        progress = Number(value.Substring(0,colon),100);
                        value = value.Substring(colon+1);
                    }
                    result.Rows.Add(new Row { Text = Plain(value,120), Progress = progress });
                    break;
                }
                case 'A':
                    Check(plugin.Allows("ui.actions") && result.Actions.Count < 32);
                    result.Actions.Add(Plain(value,24));
                    break;
                case 'E':
                case 'S': {
                    Check(plugin.Allows("storage.local"));
                    if (changed == null) {
                        changed = new HashSet<string>();
                        if (previous != null) result.Values = new Dictionary<string,string>(previous);
                        result.Raw = text.Substring(0,text.IndexOf("\n" + line[0] + ":",StringComparison.Ordinal));
                    }
                    if (line[0] == 'E') {
                        Check(Regex.IsMatch(value,@"\A[a-z][a-z0-9_]{0,30}\z") && changed.Add(value));
                        result.Values.Remove(value);
                        break;
                    }
                    int colon = value.IndexOf(':');
                    Check(colon > 0);
                    var key = value.Substring(0,colon);
                    var data = value.Substring(colon+1);
                    ValidateValue(key,data);
                    Check(changed.Add(key));
                    result.Values[key] = data;
                    Check(result.Values.Count <= 256);
                    break;
                }
                default: throw new InvalidDataException("Unknown plugin output.");
            }
        }
        PluginControl.CheckSettings(plugin,result.Controls);
        return result;
    }
}
