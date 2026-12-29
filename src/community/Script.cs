using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// One private process tree per enabled plugin. No CLR or Discord objects
// are bound into JavaScript. Only verified ASCII names cross this boundary.
internal sealed class CommunityScript : IDisposable
{
    readonly Process process;
    readonly string file;
    readonly BinaryWriter input;

    internal CommunityScript(string directory, CommunityPlugin plugin) {
        file = Path.Combine(directory, "host-" + Guid.NewGuid().ToString("N") + ".exe");
        Phoenix.Regular(directory);
        try {
            using (var stream = typeof(CommunityScript).Assembly.GetManifestResourceStream("CordPlus.CommunityHost"))
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.CopyTo(output);
            process = Process.Start(new ProcessStartInfo(file) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, WorkingDirectory = Environment.SystemDirectory
            });
            input = new BinaryWriter(process.StandardInput.BaseStream);
            var settings = new StringBuilder();
            foreach (var item in plugin.Settings)
                settings.Append("'").Append(item.Key).Append("':").Append(item.Value ? "true," : "false,");
            // Plugin metadata is parsed before the user approves installation.
            // Any script output, including a forged mask, is treated as untrusted.
            string init = @"'use strict';
var runLink = (function() {
    var callback, settings = {" + settings + @"};
    var api = Object.freeze({
        settings: {get: function(key) { return settings[key] === true; }},
        links: {beforeSend: function(fn) {
            if (callback || typeof fn !== 'function') throw Error('Expected one listener');
            callback = fn;
        }}
    });
    (function(api) {
" + plugin.Code + @"
    })(api);
    if (!callback) throw Error('Missing listener');
    return function(domain, keys) {
        var deleted = Object.create(null);
        callback({
            domain: domain,
            matchesDomain: function(s) {
                return s === domain || domain.slice(-s.length - 1) === '.' + s;
            },
            params: {
                keys: function() { return keys.slice(); },
                remove: function(name) { deleted[name] = true; }
            }
        });
        return keys.map(function(k) { return deleted[k] ? '1' : '0'; }).join('');
    };
})();
'1'";
            if (Exchange(init, 3000, 1) != "1") throw new InvalidDataException();
        } catch { Dispose(); throw; }
    }

    string Exchange(string code, int timeout, int count) {
        var task = Task.Run(() => {
            byte[] data = Encoding.Unicode.GetBytes(code);
            input.Write(code.Length);
            input.Write(data);
            input.Flush();
            char[] bits = new char[count];
            for (int i = 0; i < count; ++i) {
                int bit = process.StandardOutput.Read();
                if (bit != '0' && bit != '1') throw new InvalidDataException("Invalid plugin result.");
                bits[i] = (char)bit;
            }
            if (process.StandardOutput.Read() != '\n') throw new InvalidDataException();
            return new string(bits);
        });
        if (!task.Wait(timeout)) throw new TimeoutException("Plugin did not respond.");
        return task.Result;
    }

    internal ulong Filter(string[] parts) {
        if (parts.Length < 2 || parts.Length > 65) return 0;
        foreach (string part in parts)
            if (!Regex.IsMatch(part, @"\A[a-z0-9._~-]+\z")) return 0;
        string code = "runLink('" + parts[0] + "',['" + String.Join("','", parts, 1, parts.Length-1) + "'])";
        string bits = Exchange(code, 50, parts.Length - 1);
        ulong result = 0;
        for (int i = 0; i < bits.Length; ++i) if (bits[i] == '1') result |= 1UL << i;
        return result;
    }

    public void Dispose() {
        if (process != null) {
            try {
                if (!process.HasExited) {
                    try {
                        using (var stop = EventWaitHandle.OpenExisting(@"Local\CordPlus.Stop." + process.Id))
                            stop.Set();
                    } catch (WaitHandleCannotBeOpenedException) {}
                    if (!process.WaitForExit(500)) { process.Kill(); process.WaitForExit(500); }
                }
            } catch (InvalidOperationException) {}
            catch (System.ComponentModel.Win32Exception) {}
            process.Dispose();
        }
        // Windows may keep the image mapped briefly after an abnormal exit.
        // Retry only this instance's private file, never another active host.
        for (int attempt = 0; attempt < 6; ++attempt) {
            if (attempt != 0) Thread.Sleep(50);
            try { File.Delete(file); return; }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
    }
}
