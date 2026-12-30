using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Collections.Concurrent;

// One private process tree per enabled plugin. No CLR or Discord objects
// are bound into JavaScript. The host chooses each event and all payloads.
internal sealed class CommunityScript : IDisposable
{
    readonly Process process;
    readonly string file;
    readonly BinaryWriter input;
    readonly BinaryReader replies;
    readonly object gate = new object();
    // A dispatcher callback must never wait for another thread-pool job. With 32
    // simultaneous timers that would exhaust the pool before any pipe gets read.
    readonly BlockingCollection<string> calls = new BlockingCollection<string>(1);
    readonly AutoResetEvent ready = new AutoResetEvent(false);
    readonly Thread pipe;
    string response;
    Exception failure;
    readonly CommunityPlugin plugin;
    static readonly UnicodeEncoding Utf16 = new UnicodeEncoding(false,false,true);
    internal bool UsesLinks { get { return plugin.UsesLinks; } }
    internal bool Exited {
        get {
            try { return process.HasExited; }
            catch (InvalidOperationException) { return true; }
            catch (System.ComponentModel.Win32Exception) { return true; }
        }
    }
    internal PluginFrame Frame;
    System.Collections.Generic.List<PluginControl> registered;
    System.Collections.Generic.Dictionary<string,string> values;
    internal int WindowState, PluginCount;
    internal int PendingAction = -1;
    internal long NextTick, LastSave;
    internal bool Busy, Dirty;
    internal readonly System.Collections.Generic.Queue<Action> Queue = new System.Collections.Generic.Queue<Action>();
    internal readonly CancellationTokenSource Cancellation = new CancellationTokenSource();
    internal int Requests;
    internal long NextNotification, NextRequest;
    internal int Linked;
    internal int ResetObservations;
    internal bool BuiltinsReady;
    internal ulong EnabledBuiltins, AvailableBuiltins;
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
            pipe = new Thread(PipeLoop) { IsBackground = true };
            pipe.Start();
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
            var fields = new StringBuilder();
            if (plugin.Fields != null)
                foreach (var pair in plugin.Fields)
                    fields.Append(Quote(pair.Key)).Append(':').Append(Quote(pair.Value)).Append(',');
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
                version + "',{" + fields + "},function(api,definePlugin){\n" + plugin.Code + "\n});\n'1'";
            if (Exchange(init,3000) != "1") throw new InvalidDataException();
            Frame = Dispatch("start",0,seconds,window,count);
            WindowState = window;
            PluginCount = count;
        } catch { Dispose(); throw; }
    }

    internal static string Quote(string value) {
        return "'" + value.Replace("\\","\\\\").Replace("'","\\'").Replace("\n","\\n")
            .Replace("\r","\\r").Replace("\u2028","\\u2028").Replace("\u2029","\\u2029").Replace("\0","\\x00") + "'";
    }

    void PipeLoop() {
        try {
            foreach (string code in calls.GetConsumingEnumerable()) {
                byte[] data = Utf16.GetBytes(code);
                input.Write(code.Length);
                input.Write(data);
                input.Flush();
                int length = replies.ReadInt32();
                if (length < 2 || length > 8 * 1024 * 1024 || (length & 1) != 0) throw new InvalidDataException();
                var bytes = replies.ReadBytes(length);
                if (bytes.Length != length) throw new EndOfStreamException();
                response = Utf16.GetString(bytes);
                ready.Set();
            }
        } catch (Exception ex) {
            failure = ex;
            ready.Set();
        }
    }

    string Exchange(string code, int timeout) {
        lock (gate) {
            if (faulted || disposed || code.Length > 16 * 1024 * 1024) throw new InvalidDataException();
            try {
                calls.Add(code);
                if (!ready.WaitOne(timeout)) throw new TimeoutException("Plugin did not respond.");
                if (failure != null) throw new IOException("Plugin host closed.",failure);
                var result = response;
                response = null;
                return result;
            } catch {
                faulted = true;
                throw;
            }
        }
    }

    long Elapsed(long seconds) { return plugin.Allows("client.info") ? seconds : 0; }

    internal PluginFrame Dispatch(string kind, int index, long seconds, int window, int count, string data = "") {
        if (kind == "action" && (!plugin.Allows("ui.actions") || index < 0 || index >= Frame.Actions.Count))
            throw new InvalidDataException();
        if (kind == "tick" && !plugin.Allows("timers")) throw new InvalidDataException();
        // Omit observations even if a script replaces instance.dispatch entirely.
        string call = "instance.dispatch('" + kind + "'," + index + "," + Elapsed(seconds) + "," +
            (plugin.Allows("client.window") ? window : -1) + "," +
              (plugin.Allows("client.pluginCount") ? count : -1) + "," + Quote(data) + "," +
              (Interlocked.Exchange(ref ResetObservations,0) != 0 ? "true" : "false") + ");'1'";
        int timeout = kind == "start" ? 1500 : 150;
        lock (gate) {
            Exchange(call,timeout);
            var next = PluginFrame.Read(plugin,Exchange("instance.frame()",timeout),values ?? plugin.Storage,registered);
            registered = next.Bindings;
            values = next.Values;
            return next;
        }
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
        if (plugin.Storage != null || plugin.Allows("ui.panel") || plugin.Allows("timers") ||
            plugin.Allows("network") || plugin.Allows("ui.notifications") || plugin.Allows("ui.integrate") ||
            plugin.Allows("ui.modify") || plugin.Allows("commands") || plugin.Allows("shortcuts"))
            Interlocked.Exchange(ref Linked,1);
        return result;
    }

    public void Dispose() {
        lock (gate) {
            if (disposed) return;
            disposed = true;
            Cancellation.Cancel();
            calls.CompleteAdding();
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
        if (pipe == null || !pipe.IsAlive || pipe.Join(1000)) {
            calls.Dispose();
            ready.Dispose();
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
