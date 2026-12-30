using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;

// One STA owns the library, installation records and lifetime of each script.
// Link requests have their own bounded path, independent of dialogs or HTTP.
internal sealed partial class PluginSession : IDisposable
{
    const int Base = BadgeView.Community, Cards = Base + 4136, Slots = 256;
    readonly CommunityPlugin[] plugins = new CommunityPlugin[Slots];
    readonly CommunityScript[] scripts = new CommunityScript[Slots];
    // Low byte: 8 = disabled after failure. The upper bytes are session-only GPUI diagnostics.
    readonly int[] failures = new int[Slots];
    readonly List<Task> retiring = new List<Task>();
    enum Stage { Worker, Start, Action, Timer, Link, Stop, Event }
    void RecordFailure(int slot, Stage stage, Exception ex) {
        int reason = ex is TimeoutException ? 1 : ex is InvalidDataException ? 3 :
            ex == null || ex is IOException ? 2 : 0;
        failures[slot] = 8 | ((int)stage << 8) | (reason << 16);
    }
    readonly bool linksUnavailable;
    readonly LibraryItem[] library = new LibraryItem[BadgeView.LibrarySlots];
    readonly Dictionary<Tuple<string,string,string,string,string,string,string>,int> assigned =
        new Dictionary<Tuple<string,string,string,string,string,string,string>,int>();
    int nextEntry;
    readonly bool[] updates = new bool[Slots];
    const long CheckIntervalMs = 5 * 60 * 1000, RetryIntervalMs = 30000;
    readonly LibraryClient catalog;
    readonly Func<long> clock;
    readonly Stopwatch elapsed = Stopwatch.StartNew();
    long nextEvents;
    int windowState;
    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
    long lastCheck = -CheckIntervalMs;
    LibraryItem[] published;
    Task<LibraryItem[]> pendingCatalog;
    int lastRequest;
    readonly MemoryMappedViewAccessor view;
    readonly string directory;
    readonly int pid;
    readonly Thread ui;
    readonly ManualResetEvent stop = new ManualResetEvent(false);
    Dispatcher dispatcher;
    PluginWindow window;
    int next;
    [DllImport("user32.dll")]
    static extern bool InvalidateRect(IntPtr window, IntPtr rect, bool erase);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr window);

    void Refresh() {
        try {
            using (var client = Process.GetProcessById(pid)) {
                var handle = client.MainWindowHandle;
                if (handle != IntPtr.Zero) InvalidateRect(handle, IntPtr.Zero, false);
            }
        } catch (ArgumentException) {}
        catch (InvalidOperationException) {}
        catch (System.ComponentModel.Win32Exception) {}
    }

    internal PluginSession(string data, MemoryMappedViewAccessor view, int pid,
                           LibraryClient catalog, Func<long> clock = null) {
        this.catalog = catalog;
        this.clock = clock ?? Badges.GetTickCount64;
        this.view = view;
        this.pid = pid;
        linksUnavailable = view.ReadInt32(Base+28) == -1;
        directory = Path.Combine(data, "Plugins");
        ui = new Thread(Run) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
    }

    const int ActiveLimit = 32;
    static readonly ParallelOptions Startup = new ParallelOptions {
        MaxDegreeOfParallelism = Math.Min(6, Math.Max(1, Environment.ProcessorCount / 2))
    };

    // Restore in directory order. Only the private JS hosts run concurrently.
    // The dispatcher owns publication and the stored preference is already on disk.
    void RestorePlugins() {
        Phoenix.Regular(directory);
        var pending = new List<int>();
        bool needsWindow = false;
        foreach (string file in Directory.EnumerateFiles(directory, "cordplus-community-*.json")) {
            if (next == Slots || stop.WaitOne(0)) break;
            try {
                var p = CommunityPlugin.Load(file);
                int slot = Publish(p,null,true);
                if (!p.Enabled || p.UpdateOnly || Blocked(p)) continue;
                if (pending.Count == ActiveLimit) { view.Write(Base+24,1); continue; }
                needsWindow |= p.Allows("client.window");
                pending.Add(slot);
            } catch (Exception) { view.Write(Base+24,1); }
        }
        if (next == 0) return;
        if (needsWindow) windowState = ReadWindow();
        Parallel.For(0,pending.Count,Startup,order => {
            if (stop.WaitOne(0)) return;
            int slot = pending[order];
            var plugin = plugins[slot];
            try {
                var script = new CommunityScript(directory,plugin,Seconds,windowState,order+1);
                scripts[slot] = script;
                plugin.Controls = script.Frame.Controls;
                ApplyFrame(plugin,script,script.Frame);
                script.NextTick = Seconds + script.Frame.Interval;
                script.LastSave = Seconds;
            } catch (Exception ex) {
                var failedScript = Interlocked.Exchange(ref scripts[slot],null);
                RecordFailure(slot,Stage.Start,ex);
                plugin.Enabled = false;
                if (failedScript != null) {
                    try { failedScript.Dispose(); } catch (Exception) { view.Write(Base+24,1); }
                }
                try { plugin.Save(directory,true); } catch (Exception) { view.Write(Base+24,1); }
            }
        });
        for (int i = 0; i < next; i++) if (plugins[i] != null) CardFlags(i);
        RefreshIntegrations();
        view.Write(Base,Array.Exists(scripts,s => s != null && s.UsesLinks) ? 1 : 0);
        Refresh();
    }

    void Run() {
        dispatcher = Dispatcher.CurrentDispatcher;
        feedSequence = view.ReadUInt32(BadgeView.Feed+4);
        actions = new NativeActions(view);
        Thread worker = null;
        try {
            actions.Begin();
            actions.End(0,0);
            PublishCommands(true);
            view.Write(Base, 0);
            if (!linksUnavailable) view.Write(Base+28, 0);
            view.Write(Base+16, view.ReadInt32(Base+12));
            view.Write(Base+24, 0);
            view.Write(BadgeView.Library+4, 0);
            for (int i = 0; i < library.Length; ++i) view.Write(Entry(i), 0);
            Phoenix.Regular(Path.GetDirectoryName(directory));
            for (int i = 0; i < Slots; ++i) {
                if (view.ReadByte(Cards + i*384 + 4) != 0) next = i+1;
                view.Write(Cards + i*384, 0);
            }
            if (Directory.Exists(directory)) RestorePlugins();
            if (!linksUnavailable) {
                worker = new Thread(Serve) { IsBackground = true };
                worker.Start();
            }
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
            timer.Tick += (s,e) => {
                if (stop.WaitOne(0)) {
                    timer.Stop();
                    if (window != null) window.Close();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                    return;
                }
                try {
                    if (window != null) FitWindow();
                    PollIntegrations();
                    if (catalog != null) PollCatalog();
                    if (elapsed.ElapsedMilliseconds >= nextEvents) {
                        nextEvents = elapsed.ElapsedMilliseconds + 1000;
                        PollEvents();
                    }
                } catch (Exception) { Error(); }
                int command = view.ReadInt32(Base+4);
                if (command == view.ReadInt32(Base+8)) return;
                bool failedCommand = false;
                try { Handle(command & 16383, (command & 16384) != 0); }
                catch (Exception) { failedCommand = true; }
                // Clear any optimistic star before asking the UI to show a save failure.
                view.Write(Base+8, command);
                if (failedCommand) Error();
            };
            timer.Start();
            Dispatcher.Run();
        } catch (Exception) { Error(); }
        finally {
            stop.Set();
            view.Write(BadgeView.Feed,0);
            actions.Begin();
            actions.End(0,0);
            bindings.Clear();
            PublishCommands(true);
            CloseSurfaces();
            if (worker != null && worker.IsAlive) worker.Join();
            view.Write(Base, 0);
            Parallel.For(0,Slots,Startup,i => {
                var script = scripts[i];
                if (script == null) return;
                try {
                    Finish(i);
                    if (script.Dirty) plugins[i].Save(directory,true);
                } catch (Exception) {}
                try { script.Dispose(); } catch (Exception) { view.Write(Base+24,1); }
            });
            Task.WaitAll(retiring.ToArray());
        }
    }

    void Error() {
        view.Write(Base+24, 1);
        Refresh();
    }

    static int Entry(int slot) {
        return BadgeView.Library + 8 + BadgeView.LibraryStride * slot;
    }

    // Reuse the existing dispatcher tick. A page visit can retry a failed
    // check after 30 seconds; opening it repeatedly never bypasses the limit.
    void PollCatalog() {
        int request = view.ReadInt32(BadgeView.Library);
        bool opened = request != lastRequest;
        lastRequest = request;
        long interval = opened && published == null ? RetryIntervalMs : CheckIntervalMs;
        if (clock() - lastCheck >= interval) LoadLibrary();
    }

    async void LoadLibrary() {
        try { await RefreshCatalog(); }
        catch (Exception) { Error(); }
    }

    // A settings click can arrive while the Plugins page is still loading.
    Task<LibraryItem[]> RefreshCatalog() {
        if (pendingCatalog == null || pendingCatalog.IsCompleted) pendingCatalog = ReadCatalog();
        return pendingCatalog;
    }

    async Task<LibraryItem[]> ReadCatalog() {
        lastCheck = clock();
        LibraryItem[] items;
        try {
            items = await catalog.Check();
        } catch (Exception) {
            // A transient failure must not discard a previously verified catalog.
            if (!stop.WaitOne(0) && published == null && view.ReadInt32(BadgeView.Library+4) != 2)
                PublishLibrary(new[]{LibraryItem.Example()}, true);
            return null;
        }
        if (!stop.WaitOne(0) && items != published) {
            PublishLibrary(items, false);
            published = items;
        }
        return items;
    }

    internal async Task<CommunityPlugin> FetchUpdate(CommunityPlugin installed) {
        var entries = await RefreshCatalog();
        if (entries == null) throw new InvalidDataException("Could not check the GitHub catalog. Try again later.");
        var item = Array.Find(entries, entry => entry.id == installed.Id);
        if (item == null) throw new InvalidDataException("This plugin isn't listed in Community Plugins.");
        if (!item.IsUpdateFor(installed)) return null;
        return await catalog.Fetch(item);
    }

    internal Task<CommunityPlugin> FetchPlugin(LibraryItem item) {
        return item.bundled == null ? catalog.Fetch(item) : Task.FromResult(item.bundled);
    }

    // GPUI may borrow captions past a render. Reuse an existing slot only
    // for the same entry, leaving older strings intact until Discord exits.
    internal void PublishLibrary(LibraryItem[] items, bool offline) {
        var current = new LibraryItem[library.Length];
        foreach (var item in items) {
            var key = Tuple.Create(item.id,item.sha256,item.path,item.name,item.version,item.author,item.description);
            int i;
            if (!assigned.TryGetValue(key,out i)) {
                while (nextEntry < current.Length && view.ReadByte(Entry(nextEntry)+4) != 0) ++nextEntry;
                if (nextEntry == current.Length) throw new InvalidOperationException("Restart Discord to reload the library.");
                i = nextEntry++;
                int entry = Entry(i);
                Write(entry+4, item.name);
                Write(entry+68, item.description);
                Write(entry+260, item.author + "  ·  v" + item.version);
                Write(entry+412, "cordplus-review-" + i);
                assigned.Add(key,i);
            }
            current[i] = item;
        }
        Array.Copy(current, library, library.Length);
        LibraryStatus();
        view.Write(BadgeView.Library+4, offline ? 2 : 1);
        Refresh();
    }

    void LibraryStatus() {
        Thread.MemoryBarrier();
        Array.Clear(updates, 0, updates.Length);
        var installed = new Dictionary<string,int>();
        for (int i = 0; i < next; ++i)
            if (plugins[i] != null) installed[plugins[i].Id] = i;
        for (int i = 0; i < nextEntry; ++i) {
            var item = library[i];
            int slot;
            int state = item == null ? 0 : 1;
            if (item != null && installed.TryGetValue(item.id,out slot)) {
                updates[slot] = item.IsUpdateFor(plugins[slot]);
                state = updates[slot] ? 2 : 3;
            }
            view.Write(Entry(i), state);
        }
        for (int i = 0; i < Slots; ++i)
            if (plugins[i] != null) CardFlags(i);
    }

    void FitWindow() {
        var owner = new WindowInteropHelper(window).Owner;
        if (!IsWindowVisible(owner)) { window.Close(); return; }
        if (!IsIconic(owner)) BackgroundSession.FitEditor(window, owner);
    }

    void Handle(int action, bool value) {
        int i = action >= 1088 ? action - 1088 : action >= 832 ? action - 832 : action - 576;
        if (action >= 1344 + library.Length) return;
        if (action == 512 || action >= 1088) {
            if (window != null) { window.Activate(); return; }
            var item = action >= 1344 ? library[action-1344] : null;
            var plugin = action >= 1088 && action < 1344 ? plugins[i] : null;
            if (action != 512 && plugin == null && item == null) return;
            IntPtr owner;
            using (var client = Process.GetProcessById(pid)) owner = client.MainWindowHandle;
            if (!IsWindowVisible(owner) || IsIconic(owner)) return;
            var dialog = new PluginWindow(this, plugin);
            new WindowInteropHelper(dialog).Owner = owner;
            BackgroundSession.FitEditor(dialog, owner);
            dialog.Closed += (s,e) => window = null;
            if (item != null) dialog.ReviewItem(item);
            dialog.Show();
            window = dialog;
            dialog.Activate();
        } else if (action >= 576 && plugins[i] != null) {
            if (action < 832) {
                if (failures[i] == 0 && !Blocked(plugins[i])) Enable(i, value);
            }
            else {
                bool was = plugins[i].Favorite;
                plugins[i].Favorite = value;
                try { plugins[i].Save(directory, true); }
                catch { plugins[i].Favorite = was; throw; }
                Flags(i);
            }
        }
    }

    void Write(int offset, string text) {
        byte[] bytes = CommunityPlugin.Utf8.GetBytes(text);
        view.WriteArray(offset, bytes, 0, bytes.Length);
        view.Write(offset + bytes.Length, (byte)0);
    }

    int Publish(CommunityPlugin p, CommunityScript active = null, bool restoring = false) {
        int i = next++, card = Cards + 384*i;
        plugins[i] = p;
        failures[i] = 0;
        Interlocked.Exchange(ref scripts[i], active);
        Write(card+4, p.Name);
        Write(card+68, p.Description);
        Write(card+260, "cordplus-custom-" + i);
        Write(card+288, "cordplus-tile-custom-" + i);
        Write(card+316, "cordplus-gear-custom-" + i);
        Write(card+344, "cordplus-star-custom-" + i);
        Write(card+372, "cp-info-" + i.ToString("D3",System.Globalization.CultureInfo.InvariantCulture));
        if (!restoring) Flags(i);
        return i;
    }

    void CardFlags(int i) {
        var p = plugins[i];
        Thread.MemoryBarrier();
        // Keep the user's choice on disk across a temporarily unavailable API.
        int state = p != null && (Blocked(p) || p.UpdateOnly) ? 16 :
            failures[i] != 0 ? failures[i] : scripts[i] != null ? 2 : 0;
        view.Write(Cards + 384*i, p == null ? 0 : 1 | state | (p.Favorite ? 4 : 0) | (updates[i] ? 32 : 0));
    }

    void Flags(int i) {
        CardFlags(i);
        RefreshIntegrations();
        view.Write(Base, Array.Exists(scripts, s => s != null && s.UsesLinks) ? 1 : 0);
        Refresh();
    }

    long Seconds { get { return elapsed.ElapsedMilliseconds / 1000; } }
    bool Blocked(CommunityPlugin p) { return linksUnavailable && p.UsesLinks; }
    int ActiveCount() {
        int count = 0;
        foreach (var script in scripts) if (script != null) ++count;
        return count;
    }

    IntPtr discordWindow;
    int ReadWindow() {
        try {
            if (discordWindow == IntPtr.Zero || !IsWindowVisible(discordWindow))
                using (var process = Process.GetProcessById(pid)) discordWindow = process.MainWindowHandle;
            if (discordWindow == IntPtr.Zero) return 0;
            if (IsIconic(discordWindow)) return 2;
            var foreground = GetForegroundWindow();
            return foreground == discordWindow || (window != null &&
                foreground == new WindowInteropHelper(window).Handle) ? 1 : 0;
        } catch (ArgumentException) { return 0; }
        catch (InvalidOperationException) { return 0; }
    }

    // Sample at most once per second and only for a subscribed plugin.
    // Neither the foreground window handle nor its title is sent to scripts.
    void PollEvents() {
        int count = ActiveCount();
        bool sampled = false;
        for (int i = 0; i < Slots; ++i) {
            var s = scripts[i];
            var p = plugins[i];
            if (s == null || s.Busy) continue;
            if (s.Exited) {
                StopFailed(i,s);
                continue;
            }
            if (p.Allows("client.window") && !sampled) {
                windowState = ReadWindow();
                sampled = true;
            }
            if (s.Dirty && Seconds - s.LastSave >= 30) {
                s.LastSave = Seconds;
                try { p.Save(directory,true); s.Dirty = false; }
                catch (Exception) { Error(); }
            }
            bool tick = s.Frame.Interval > 0 && Seconds >= s.NextTick;
            bool refresh = Interlocked.Exchange(ref s.Linked,0) != 0 ||
                (p.Allows("client.window") && s.WindowState != windowState) ||
                (p.Allows("client.pluginCount") && s.PluginCount != count);
            if (tick || refresh) RunEvent(i,tick ? "tick" : "refresh",0,count);
        }
    }

    internal PluginFrame Panel(CommunityPlugin p) {
        int i = Array.IndexOf(plugins,p);
        return i < 0 || scripts[i] == null ? null : scripts[i].Frame;
    }

    internal void Click(CommunityPlugin p, int index) {
        int i = Array.IndexOf(plugins,p);
        if (i < 0 || scripts[i] == null || !p.Allows("ui.actions")) return;
        if (scripts[i].Busy) { scripts[i].PendingAction = index; return; }
        RunEvent(i,"action",index,ActiveCount());
    }

    static void ApplyFrame(CommunityPlugin p, CommunityScript s, PluginFrame frame) {
        s.Frame = frame;
        if (p.Storage == null || ReferenceEquals(p.Storage,frame.Values)) return;
        bool changed = frame.Values.Count != p.Storage.Count;
        foreach (var pair in frame.Values) {
            string value;
            if (!p.Storage.TryGetValue(pair.Key,out value) || value != pair.Value) changed = true;
        }
        if (changed) {
            p.Storage = frame.Values;
            s.Dirty = true;
        }
    }

    async void RunEvent(int i, string kind, int index, int count, string data = "") {
        var s = scripts[i];
        var p = plugins[i];
        s.Busy = true;
        s.WindowState = windowState;
        s.PluginCount = count;
        if (kind == "tick") s.NextTick = Seconds + s.Frame.Interval;
        try {
            var nextFrame = await Task.Run(() => s.Dispatch(kind,index,Seconds,s.WindowState,count,data));
            if (scripts[i] != s || stop.WaitOne(0)) return;
            bool redraw = s.Frame.Raw != nextFrame.Raw;
            bool newBindings = !ReferenceEquals(s.Frame.Bindings,nextFrame.Bindings);
            if (nextFrame.Interval != s.Frame.Interval) s.NextTick = Seconds + nextFrame.Interval;
            ApplyFrame(p,s,nextFrame);
            if (s.Frame.Requests.Count != 0) {
                var requests = s.Frame.Requests.ToArray();
                s.Frame.Requests.Clear();
                ProcessRequests(i,s,requests);
            }
            if (newBindings) RefreshIntegrations();
            if (redraw && window != null) window.RefreshPanel(p);
        } catch (Exception ex) {
            var stage = kind == "tick" ? Stage.Timer :
                kind == "action" || kind == "binding" ? Stage.Action : Stage.Event;
            StopFailed(i,s,stage,ex);
            return;
        } finally { s.Busy = false; }
        while (!s.Busy && scripts[i] == s && s.Queue.Count > 0) s.Queue.Dequeue()();
        if (!s.Busy && scripts[i] == s && s.PendingAction >= 0) {
            int pending = s.PendingAction;
            s.PendingAction = -1;
            Click(p,pending);
        }
    }

    // Called on the dispatcher. Detach first, even if persisting the disabled
    // flag or releasing a dead process fails. Never stop a replacement instance.
    void StopFailed(int slot, CommunityScript owner, Stage stage = Stage.Worker, Exception ex = null) {
        if (stop.WaitOne(0) || scripts[slot] != owner) return;
        var plugin = plugins[slot];
        Interlocked.Exchange(ref scripts[slot],null);
        RecordFailure(slot,stage,ex);
        plugin.Enabled = false;
        owner.Queue.Clear();
        // A hung worker can take several seconds to exit. Its independent
        // shutdown must not occupy the dispatcher serving healthy scripts.
        retiring.RemoveAll(task => task.IsCompleted);
        retiring.Add(Task.Run(() => {
            try { owner.Dispose(); } catch (Exception) { Error(); }
        }));
        try { Flags(slot); } catch (Exception) { Error(); }
        try { plugin.Save(directory,true); } catch (Exception) { Error(); }
        try { if (window != null) window.RefreshPanel(plugin); } catch (Exception) { Error(); }
    }

    void Finish(int i) {
        var s = scripts[i];
        if (s == null) return;
        try {
            ApplyFrame(plugins[i],s,s.Dispatch("stop",0,Seconds,windowState,ActiveCount()));
        } catch (Exception ex) { RecordFailure(i,Stage.Stop,ex); }
    }

    int CountAfterStart(bool replacingActive) {
        int count = ActiveCount() + (replacingActive ? 0 : 1);
        if (count > ActiveLimit)
            throw new InvalidOperationException("Up to 32 community plugins can run at once.");
        return count;
    }

    CommunityScript StartActive(CommunityPlugin p, int count) {
        if (p.Allows("client.window")) windowState = ReadWindow();
        var script = new CommunityScript(directory, p, Seconds, windowState, count);
        p.Controls = script.Frame.Controls;
        script.NextTick = Seconds + script.Frame.Interval;
        script.LastSave = Seconds;
        return script;
    }

    void Enable(int index, bool enabled) {
        var p = plugins[index];
        if (p.UpdateOnly) return;
        CommunityScript fresh = null;
        if (enabled && !Blocked(p) && failures[index] == 0) {
            int count = CountAfterStart(scripts[index] != null);
            try {
                fresh = StartActive(p, count);
            }
            catch (Exception ex) {
                if (scripts[index] != null) throw;
                RecordFailure(index,Stage.Start,ex);
                Flags(index);
                return;
            }
        }
        if (!enabled && failures[index] == 0) Finish(index);
        bool was = p.Enabled;
        var oldStorage = p.Storage;
        if (fresh != null && p.Storage != null) p.Storage = fresh.Frame.Values;
        p.Enabled = enabled;
        try { p.Save(directory, true); }
        catch {
            if (fresh != null) fresh.Dispose();
            if (enabled) { p.Enabled = was; p.Storage = oldStorage; throw; }
            Error();
        }
        var previous = Interlocked.Exchange(ref scripts[index], fresh);
        if (enabled) view.Write(Base+24, 0);
        Flags(index);
        if (previous != null) previous.Dispose();
    }

    internal CommunityPlugin Find(string id) {
        return Array.Find(plugins, p => p != null && p.Id == id);
    }

    internal bool HasRecord(CommunityPlugin p) {
        return File.Exists(p.FileName(directory));
    }

    internal void Install(CommunityPlugin p, CommunityPlugin previous, bool replaceUnreadable = false, bool update = false) {
        if (Find(p.Id) != previous || (previous != null && p.Id != previous.Id))
            throw new InvalidOperationException("This plugin ID is already in use or does not match.");
        if (update && (previous == null || new Version(p.Version) <= new Version(previous.Version)))
            throw new InvalidOperationException("This update is no longer newer than the installed plugin.");
        // GPUI borrows the card strings. A normal version bump can keep the same slot.
        int old = previous == null ? -1 : Array.IndexOf(plugins,previous);
        bool reuse = update && previous.Name == p.Name && previous.Description == p.Description;
        if (!reuse && next >= Slots) throw new InvalidOperationException("No free slots. Remove unused plugins and restart Discord.");
        Directory.CreateDirectory(directory);
        Phoenix.Regular(directory);
        if (previous != null) {
            p.Favorite = previous.Favorite;
            p.Restore(previous);
        }
        using (var test = new CommunityScript(directory, p)) {
            p.Controls = test.Frame.Controls;
            if (test.UsesLinks) test.Filter(new[]{"example.com","utm_source"});
        }
        // Only a reviewed catalog update may resume an enabled plugin. Prepare
        // the replacement before changing the file or disturbing a running copy.
        p.Enabled = update && previous.Enabled;
        CommunityScript fresh = null;
        try {
            if (p.Enabled && !Blocked(p)) {
                fresh = StartActive(p, CountAfterStart(scripts[old] != null));
                if (p.Storage != null) p.Storage = fresh.Frame.Values;
            }
            p.Save(directory, previous != null || replaceUnreadable);
        } catch {
            if (fresh != null) fresh.Dispose();
            throw;
        }
        CommunityScript retired = null;
        if (reuse) {
            retired = Interlocked.Exchange(ref scripts[old], fresh);
            plugins[old] = p;
            failures[old] = 0;
            updates[old] = false;
            Flags(old);
        } else {
            if (previous != null) retired = Detach(old);
            Publish(p, fresh);
        }
        LibraryStatus();
        Refresh();
        if (retired != null) retired.Dispose();
    }

    internal void Configure(CommunityPlugin p, Dictionary<string,bool> choices, Dictionary<string,int> numbers, Dictionary<string,string> fields = null) {
        var oldFields = p.Fields;
        var oldControls = p.Controls;
        if (fields != null) p.Fields = fields;
        var old = p.Settings;
        var oldNumbers = p.Numbers;
        p.Settings = choices;
        p.Numbers = numbers;
        try { Enable(Array.IndexOf(plugins, p), p.Enabled); }
        catch { p.Settings = old; p.Numbers = oldNumbers; p.Fields = oldFields; p.Controls = oldControls; throw; }
    }

    CommunityScript Detach(int i) {
        var script = Interlocked.Exchange(ref scripts[i], null);
        plugins[i] = null;
        Flags(i);
        return script;
    }

    internal void Uninstall(CommunityPlugin p) {
        Phoenix.Regular(directory);
        Phoenix.Regular(p.FileName(directory));
        File.Delete(p.FileName(directory));
        var script = Detach(Array.IndexOf(plugins,p));
        if (script != null) script.Dispose();
        LibraryStatus();
        Refresh();
    }

    internal static bool Protected(string[] parts) {
        foreach (var key in parts) {
            if (key == "sig" || key == "signature" || key == "token" || key == "access_token" ||
                key == "expires" || key == "policy" || key == "hmac" || key == "hash" ||
                key == "key-pair-id" || key == "hm" || key.StartsWith("x-amz-") ||
                key.StartsWith("x-goog-")) return true;
        }
        return false;
    }

    ulong Filter(string[] parts) {
        if (Protected(parts)) return 0;
        ulong mask = 0;
        for (int i = 0; i < Slots; ++i) {
            var script = Volatile.Read(ref scripts[i]);
            if (script == null || !script.UsesLinks) continue;
            try { mask |= script.Filter(parts,Seconds); }
            catch (Exception ex) {
                int index = i;
                dispatcher.BeginInvoke(new Action(() => StopFailed(index,script,Stage.Link,ex)));
                // Other isolated scripts can still filter this same link.
                continue;
            }
        }
        return mask;
    }

    void Serve() {
        try {
            using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CordPlus.Links." + pid))
            using (var reply = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CordPlus.Reply." + pid)) {
                var events = new WaitHandle[]{stop, request};
                var buffer = new byte[4096];
                view.Write(Base+28, 1);
                while (WaitHandle.WaitAny(events) == 1) {
                    int n = view.ReadInt32(Base+12), size = view.ReadInt32(Base+20);
                    if (view.ReadInt32(Base+16) == n) continue;
                    ulong mask = 0;
                    if (size > 0 && size <= buffer.Length) {
                        view.ReadArray(Base+40, buffer, 0, size);
                        mask = Filter(System.Text.Encoding.ASCII.GetString(buffer,0,size).Split('\n'));
                        Array.Clear(buffer,0,size);
                        view.WriteArray(Base+40, buffer, 0, size);
                    }
                    view.Write(Base+32, mask);
                    Thread.MemoryBarrier();
                    view.Write(Base+16, n);
                    reply.Set();
                }
            }
        } catch (Exception) { Error(); }
        finally { view.Write(Base+28, 0); }
    }

    public void Dispose() {
        stop.Set();
        ui.Join();
        stop.Dispose();
    }
}
