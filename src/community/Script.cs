using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// One private process tree per enabled plugin. No CLR or Discord objects
// are bound into JavaScript. The host chooses each event and all payloads.
internal sealed class CommunityScript : IDisposable
{
    readonly Process process;
    readonly string file;
    readonly BinaryWriter input;
    readonly BinaryReader replies;
    readonly object gate = new object();
    readonly CommunityPlugin plugin;
    static readonly UnicodeEncoding Utf16 = new UnicodeEncoding(false,false,true);
    internal bool UsesLinks { get { return plugin.UsesLinks; } }
    internal PluginFrame Frame;
    internal int WindowState, PluginCount;
    internal int PendingAction = -1;
    internal long NextTick, LastSave;
    internal bool Busy, Dirty;
    internal int Linked;
    bool faulted, disposed;

    internal CommunityScript(string directory, CommunityPlugin plugin, long seconds = 0, int window = 0, int count = 0) {
        if (plugin.UpdateOnly) throw new InvalidDataException("This plugin needs an update.");
        this.plugin = plugin;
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
            replies = new BinaryReader(process.StandardOutput.BaseStream);
            using (var stream = typeof(CommunityScript).Assembly.GetManifestResourceStream("CordPlus.Runtime"))
            using (var reader = new StreamReader(stream,CommunityPlugin.Utf8))
                if (Exchange("'use strict';\n" + reader.ReadToEnd() + "\n'1'",3000) != "1")
                    throw new InvalidDataException();

            var settings = new StringBuilder();
            foreach (var item in plugin.Settings)
                settings.Append("'").Append(item.Key).Append("':").Append(item.Value ? "true," : "false,");
            if (plugin.Numbers != null)
                foreach (var item in plugin.Numbers)
                    settings.Append("'").Append(item.Key).Append("':").Append(item.Value).Append(",");
            var storage = new StringBuilder();
            if (plugin.Storage != null)
                foreach (var item in plugin.Storage) {
                    PluginFrame.ValidateValue(item.Key,item.Value);
                    storage.Append("'").Append(item.Key).Append("':'")
                        .Append(item.Value.Replace("\\","\\\\").Replace("'","\\'")).Append("',");
                }
            string version = plugin.Allows("client.info") ? Phoenix.Label(Phoenix.VersionNumber) : "";
            string init = "'use strict'; var instance = createPlugin(['" +
                String.Join("','",plugin.Grants) + "'],{" + settings + "},{" + storage + "},'" +
                version + "',function(api,definePlugin){\n" + plugin.Code + "\n});\n'1'";
            if (Exchange(init,3000) != "1") throw new InvalidDataException();
            Frame = Dispatch("start",0,seconds,window,count);
            WindowState = window;
            PluginCount = count;
        } catch { Dispose(); throw; }
    }

    string Exchange(string code, int timeout) {
        lock (gate) {
            if (faulted || disposed || code.Length > 80000) throw new InvalidDataException();
            var task = Task.Run(() => {
                byte[] data = Utf16.GetBytes(code);
                input.Write(code.Length);
                input.Write(data);
                input.Flush();
                int length = replies.ReadInt32();
                if (length < 2 || length > 8192 || (length & 1) != 0) throw new InvalidDataException();
                var bytes = replies.ReadBytes(length);
                if (bytes.Length != length) throw new EndOfStreamException();
                return Utf16.GetString(bytes);
            });
            try {
                if (!task.Wait(timeout)) throw new TimeoutException("Plugin did not respond.");
                return task.Result;
            } catch {
                faulted = true;
                throw;
            }
        }
    }

    long Elapsed(long seconds) { return plugin.Allows("client.info") ? seconds : 0; }

    internal PluginFrame Dispatch(string kind, int index, long seconds, int window, int count) {
        if (kind == "action" && (!plugin.Allows("ui.actions") || index < 0 || index >= Frame.Actions.Count))
            throw new InvalidDataException();
        if (kind == "tick" && !plugin.Allows("timers")) throw new InvalidDataException();
        // Omit observations even if a script replaces instance.dispatch entirely.
        string call = "instance.dispatch('" + kind + "'," + index + "," + Elapsed(seconds) + "," +
            (plugin.Allows("client.window") ? window : -1) + "," +
            (plugin.Allows("client.pluginCount") ? count : -1) + ")";
        var next = PluginFrame.Read(plugin,Exchange(call,kind == "start" ? 1000 : 80));
        return next;
    }

    internal ulong Filter(string[] parts, long seconds = 0) {
        if (!UsesLinks || parts.Length < 2 || parts.Length > 65) return 0;
        foreach (string part in parts)
            if (!Regex.IsMatch(part, @"\A[a-z0-9._~-]+\z")) return 0;
        string code = "instance.link('" + parts[0] + "',['" + String.Join("','", parts, 1, parts.Length-1)
            + "']," + Elapsed(seconds) + ")";
        string bits = Exchange(code,50);
        if (bits.Length != parts.Length - 1 || !Regex.IsMatch(bits,@"\A[01]+\z")) throw new InvalidDataException();
        ulong result = 0;
        for (int i = 0; i < bits.Length; ++i) if (bits[i] == '1') result |= 1UL << i;
        if (result != 0 && !plugin.Allows("links.removeParams")) throw new InvalidDataException();
        if (plugin.Storage != null || plugin.Allows("ui.panel") || plugin.Allows("timers"))
            Interlocked.Exchange(ref Linked,1);
        return result;
    }

    public void Dispose() {
        lock (gate) {
            if (disposed) return;
            disposed = true;
        }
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
            if (input != null) input.Dispose();
            if (replies != null) replies.Dispose();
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
