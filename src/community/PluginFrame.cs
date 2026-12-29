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
    }
    internal readonly List<Row> Rows = new List<Row>();
    internal readonly List<string> Actions = new List<string>();
    internal readonly Dictionary<string,string> Values = new Dictionary<string,string>();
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
        Check(!String.IsNullOrEmpty(value) && value.Length <= 129);
        if (value[0] == 's') Plain(value.Substring(1),128);
        else if (value[0] == 'n') {
            int number;
            Check(int.TryParse(value.Substring(1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number));
        } else Check(value == "b0" || value == "b1");
    }

    internal static PluginFrame Read(CommunityPlugin plugin, string text) {
        Check(text.Length <= 4096);
        var lines = text.Split('\n');
        Check(lines.Length <= 29 && lines[0].StartsWith("T:", StringComparison.Ordinal));
        var result = new PluginFrame { Raw = text, Interval = Number(lines[0].Substring(2),3600) };
        Check(result.Interval == 0 || plugin.Allows("timers"));
        for (int i = 1; i < lines.Length; ++i) {
            var line = lines[i];
            Check(line.Length >= 3 && line[1] == ':');
            string value = line.Substring(2);
            switch (line[0]) {
                case 'L':
                case 'P': {
                    Check(plugin.Allows("ui.panel") && result.Rows.Count < 8);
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
                    Check(plugin.Allows("ui.actions") && result.Actions.Count < 4);
                    result.Actions.Add(Plain(value,24));
                    break;
                case 'S': {
                    Check(plugin.Allows("storage.local") && result.Values.Count < 16);
                    int colon = value.IndexOf(':');
                    Check(colon > 0);
                    var key = value.Substring(0,colon);
                    var data = value.Substring(colon+1);
                    ValidateValue(key,data);
                    result.Values.Add(key,data);
                    break;
                }
                default: throw new InvalidDataException("Unknown plugin output.");
            }
        }
        return result;
    }
}
