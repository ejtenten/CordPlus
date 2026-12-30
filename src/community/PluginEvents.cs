using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal sealed partial class PluginSession {
    const int Feed = BadgeView.Feed;
    uint feedSequence;
    int subscriptions;
    long nextProbe;
    ulong profile, channel;
    long profileAt;
    readonly Dictionary<ulong,ulong> observed = new Dictionary<ulong,ulong>();
    readonly Queue<ulong> history = new Queue<ulong>();
    readonly List<Binding> bindings = new List<Binding>();
    sealed class Binding {
        internal PluginControl Item;
        internal CommunityScript Script;
        internal int Slot, Index, Token;
    }

    void RefreshIntegrations() {
        int mask = 0;
        var old = new Dictionary<int,Binding>();
        foreach (var binding in bindings) old.Add(binding.Slot*32 + binding.Index,binding);
        var current = new List<Binding>();
        for (int i = 0; i < scripts.Length; i++) {
            var script = scripts[i];
            if (script == null) continue;
            var p = plugins[i];
            if (script.Frame.Requests.Count != 0) {
                var requests = script.Frame.Requests.ToArray();
                script.Frame.Requests.Clear();
                dispatcher.BeginInvoke(new Action<int,CommunityScript,PluginControl[]>(ProcessRequests),i,script,requests);
            }
            if (p.Allows("client.navigation")) mask |= 1;
            if (p.Allows("client.messages")) mask |= 2;
            if (p.Allows("client.profiles")) mask |= 4;
            if (p.Allows("client.voice")) mask |= 64;
            if (p.Allows("client.theme")) mask |= 128;
            if (p.Allows("client.builtins")) mask |= 1 << 23;
            if (p.Allows("client.changes")) mask |= 16384 | 32768;
            for (int j = 0; j < script.Frame.Bindings.Count; j++) {
                var item = script.Frame.Bindings[j];
                if (item.hidden) continue;
                if (NativeActions.Placement(item.placement) != 0) mask |= NativeActions.Click;
                Binding b;
                bool same = old.TryGetValue(i*32+j,out b) && b.Script == script &&
                    (b.Item == item || (item.type != "patch" && item.serial > 0 && b.Item.serial == item.serial &&
                    b.Item.placement == item.placement && b.Item.Caption == item.Caption &&
                    b.Item.type == item.type && b.Item.value == item.value &&
                    b.Item.priority == item.priority && b.Item.key == item.key));
                current.Add(same ? b : new Binding { Item = item, Script = script, Slot = i, Index = j });
            }
        }
        if (((subscriptions ^ mask) & 2) != 0) {
            observed.Clear();
            history.Clear();
            feedSequence = view.ReadUInt32(Feed+4);
            channel = 0;
        }
        if (mask != subscriptions) {
            if ((subscriptions & 2) != 0 && (mask & 2) == 0) {
                view.Write(Feed,mask);
                var blank = new byte[4096];
                for (int j = 0; j < 64; ++j) view.WriteArray(Feed+80+4136*j,blank,0,blank.Length);
            }
            if (((subscriptions ^ mask) & 4) != 0) {
                profile = 0;
                profileAt = view.ReadInt64(Feed+16);
            }
            if (((subscriptions ^ mask) & (1|64|128)) != 0) {
                probe = null;
                previous = new Selection();
            }
        }
        subscriptions = mask;
        view.Write(Feed,mask);
        bool changed = bindings.Count != current.Count;
        for (int i = 0; !changed && i < current.Count; ++i) {
            changed = current[i] != bindings[i];
        }
        if (changed) {
            bindings.Clear();
            bindings.AddRange(current);
            PublishActions();
            PublishCommands();
            Refresh();
        }
    }

    // Only the owning dispatcher may deliver a response. Replacements never inherit pending requests.
    void Deliver(int slot, CommunityScript owner, string kind, int index, string data) {
        if (scripts[slot] != owner || stop.WaitOne(0)) return;
        if (owner.Busy) {
            if (owner.Queue.Count < (kind == "response" ? 68 : 64)) {
                long account = view.ReadInt64(BadgeView.AccountGeneration);
                owner.Queue.Enqueue(() => {
                    if (kind != "client" || view.ReadInt64(BadgeView.AccountGeneration) == account)
                        Deliver(slot,owner,kind,index,data);
                });
            }
        } else RunEvent(slot,kind,index,ActiveCount(),data);
    }

    async void Fetch(int slot, CommunityScript s, PluginControl request) {
        string result = "-Request denied or rate limited.";
        if (s.Requests < 4 && elapsed.ElapsedMilliseconds >= s.NextRequest) {
            ++s.Requests;
            s.NextRequest = elapsed.ElapsedMilliseconds + 500;
            try { result = "+" + await PluginNetwork.Get(plugins[slot],request.value,s.Cancellation.Token); }
            catch (Exception) { result = "-HTTPS request failed."; }
            finally { --s.Requests; }
        }
        if (scripts[slot] == s && !stop.WaitOne(0)) Deliver(slot,s,"response",int.Parse(request.key),result);
    }

    [DataContract]
    internal sealed class EventData {
        [DataMember] public string name, id, channelId, text;
        [DataMember(EmitDefaultValue=false)] public bool? enabled, available;
        internal string Encode() {
            using (var buffer = new MemoryStream()) {
                new DataContractJsonSerializer(typeof(EventData)).WriteObject(buffer,this);
                return CommunityPlugin.Utf8.GetString(buffer.ToArray());
            }
        }
    }

    [DataContract]
    sealed class Builtin {
        [DataMember] public string id { get; set; }
        [DataMember] public string name { get; set; }
    }
    Builtin[] builtins;
    void PollBuiltins() {
        if (builtins == null) {
            using (var stream = typeof(PluginSession).Assembly.GetManifestResourceStream("CordPlus.Builtins"))
                builtins = (Builtin[])new DataContractJsonSerializer(typeof(Builtin[])).ReadObject(stream);
        }
        ulong enabled = view.ReadUInt64(Feed+24), available = view.ReadUInt64(Feed+32);
        for (int i = 0; i < scripts.Length; i++) {
            var s = scripts[i];
            if (s == null || !plugins[i].Allows("client.builtins")) continue;
            ulong changes = !s.BuiltinsReady ? ulong.MaxValue :
                (s.EnabledBuiltins ^ enabled) | (s.AvailableBuiltins ^ available);
            if (changes == 0 || s.Busy) continue;
            s.BuiltinsReady = true;
            s.EnabledBuiltins = enabled;
            s.AvailableBuiltins = available;
            for (int j = 0; j < builtins.Length && j < 64; ++j) {
                ulong bit = 1UL << j;
                if ((changes & bit) == 0) continue;
                Deliver(i,s,"client",0,new EventData {
                    name="builtinChange", id=builtins[j].id, text=builtins[j].name,
                    enabled=(enabled & available & bit)!=0, available=(available & bit)!=0
                }.Encode());
            }
        }
    }

    void Emit(string grant, string name, string id, string room = null, string text = null) {
        string payload = null;
        for (int i = 0; i < scripts.Length; ++i) {
            var s = scripts[i];
            if (s == null || !plugins[i].Allows(grant)) continue;
            if (payload == null) payload = new EventData { name=name, id=id, channelId=room, text=text }.Encode();
            Deliver(i,s,"client",0,payload);
        }
    }

    void Messages() {
        uint end = view.ReadUInt32(Feed+4);
        if (unchecked(end-feedSequence) > 64) feedSequence = unchecked(end-64);
        while (feedSequence != end) {
            uint seq = ++feedSequence;
            int offset = Feed+40+(int)(seq%64)*4136;
            long revision = (long)seq*2;
            if (view.ReadInt64(offset) != revision) continue;
            Thread.MemoryBarrier();
            ulong id = view.ReadUInt64(offset+8), room = view.ReadUInt64(offset+16), edit = view.ReadUInt64(offset+24);
            int length = view.ReadInt32(offset+32);
            if (length < 0 || length > 4096 || id == 0) continue;
            ulong old;
            bool known = observed.TryGetValue(id,out old);
            if ((subscriptions & 1) != 0 && room != 0 && channel != room && view.ReadInt64(offset) == revision) {
                channel = room;
                Emit("client.navigation","channelChange",room.ToString());
            }
            if ((subscriptions & 2) == 0 || (known && old == edit)) continue;
            var bytes = new byte[length];
            if ((subscriptions & 2) != 0 && length > 0) view.ReadArray(offset+40,bytes,0,length);
            Thread.MemoryBarrier();
            if (view.ReadInt64(offset) != revision) continue;
            if (!known) {
                history.Enqueue(id);
                if (history.Count > 4096) observed.Remove(history.Dequeue());
            }
            observed[id] = edit;
            Emit("client.messages",known ? "messageUpdate" : "messageCreate",id.ToString(),room.ToString(),
                    Encoding.UTF8.GetString(bytes));
        }
    }

    // Optional accessibility providers expose selection and call controls. Treat missing data as unknown.
    internal sealed class Selection {
        internal string Guild, Channel, Theme;
        internal bool? Voice;
    }
    Selection previous = new Selection();
    Task<Selection> probe;
    static Selection Probe(IntPtr handle, int mask) {
        var current = new Selection();
        try {
            var root = AutomationElement.FromHandle(handle);
            // Request one cached snapshot instead of making cross-process calls per property.
            var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            cache.Add(SelectionItemPatternIdentifiers.IsSelectedProperty);
            Condition query = new PropertyCondition(SelectionItemPatternIdentifiers.IsSelectedProperty,true);
            if ((mask & 64) != 0) {
                cache.Add(AutomationElement.NameProperty);
                query = new OrCondition(query,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
            }
            AutomationElementCollection nodes;
            using (cache.Activate()) nodes = root.FindAll(TreeScope.Descendants,query);
            int size = Math.Min(512,nodes.Count);
            bool voiceControl = false;
            for (int i = 0; i < size; i++) {
                var node = nodes[i];
                if (node.Cached.IsOffscreen) continue;
                string id = node.Cached.AutomationId ?? "";
                bool selected = Object.Equals(node.GetCachedPropertyValue(
                    SelectionItemPatternIdentifiers.IsSelectedProperty),true);
                if (selected && (mask & 1) != 0) {
                    if (id.StartsWith("guild-") || id.StartsWith("server-")) current.Guild = id.Substring(id.IndexOf('-')+1);
                    if (id.StartsWith("channel-")) current.Channel = id.Substring(8);
                }
                if ((mask & 64) != 0) {
                    string name = node.Cached.Name ?? "";
                    if (id == "voice-disconnect" || name == "Disconnect" || name == "Rozłącz") current.Voice = true;
                    if (id == "voice-connect" || name == "Mute" || name == "Unmute" || name == "Wycisz" || name == "Wyłącz wyciszenie")
                        voiceControl = true;
                }
                if ((mask & 128) != 0 && selected && id.StartsWith("theme-")) current.Theme = id.Substring(6);
            }
            if (voiceControl && current.Voice == null && size == nodes.Count) current.Voice = false;
        } catch (Exception) { return new Selection(); }
        return current;
    }

    void SelectionChanged(Selection current) {
        ulong guild;
        if (ulong.TryParse(current.Guild,out guild) && previous.Guild != current.Guild) {
            previous.Guild = current.Guild;
            Emit("client.navigation","guildChange",current.Guild);
        }
        ulong selected;
        if (ulong.TryParse(current.Channel,out selected) && selected != channel) {
            channel = selected;
            Emit("client.navigation","channelChange",current.Channel);
        }
        if (current.Theme != null && previous.Theme != current.Theme) {
            previous.Theme = current.Theme;
            Emit("client.theme","themeChange",current.Theme);
        }
        if (current.Voice.HasValue && current.Voice != previous.Voice) {
            if (current.Voice.Value || previous.Voice.HasValue)
                Emit("client.voice",current.Voice.Value ? "voiceJoin" : "voiceLeave",null);
            previous.Voice = current.Voice;
        }
    }

    void ProcessRequests(int i, CommunityScript s, PluginControl[] requests) {
        if (scripts[i] != s || stop.WaitOne(0)) return;
        try {
            foreach (var request in requests) {
                if (request.type == "get") Fetch(i,s,request);
                else if (elapsed.ElapsedMilliseconds >= s.NextNotification) {
                    s.NextNotification = elapsed.ElapsedMilliseconds + 2500;
                    NotifyPlugin(plugins[i],request);
                }
            }
        } catch (Exception) { Error(); }
    }

    void PollIntegrations() {
        if (actions.AccountChanged()) {
            observed.Clear();
            history.Clear();
            profile = channel = 0;
            feedSequence = view.ReadUInt32(BadgeView.AccountFeed);
            profileAt = 0;
            probe = null;
            previous = new Selection();
            foreach (var b in bindings) b.Token = 0;
            foreach (var script in scripts) if (script != null) {
                Interlocked.Exchange(ref script.ResetObservations,1);
                script.BuiltinsReady = false;
            }
            PublishActions();
            PublishCommands(true);
            Refresh();
        }
        PollCommands();
        if (subscriptions == 0 && bindings.Count == 0) return;
        if ((subscriptions & (1 << 23)) != 0) PollBuiltins();
        if ((subscriptions & 3) != 0) Messages();
        long stamp = view.ReadInt64(Feed+16);
        if ((subscriptions & 4) != 0 && stamp != 0 && stamp != profileAt) {
            ulong id = view.ReadUInt64(Feed+8);
            if (id != 0 && (id != profile || stamp - profileAt > 1500)) {
                profile = id;
                Emit("client.profiles","userProfileOpen",id.ToString());
            }
            profileAt = stamp;
        }
        if ((subscriptions & (NativeActions.Click|16384|32768)) != 0) actions.Poll(OnNativeAction,OnCacheChange);
        if ((subscriptions & (1|64|128)) != 0 && elapsed.ElapsedMilliseconds >= nextProbe) {
            nextProbe = elapsed.ElapsedMilliseconds + 1000;
            if (probe != null && probe.IsCompleted) {
                if (!probe.IsFaulted) SelectionChanged(probe.Result);
                probe = null;
            }
            IntPtr handle = OwnerWindow();
            if (probe == null && handle != IntPtr.Zero && handle == GetForegroundWindow()) {
                int mask = subscriptions;
                probe = Task.Run(() => Probe(handle,mask));
            }
        }
        if (bindings.Exists(b => b.Item.placement == "shortcut")) PollShortcuts();
    }

    void OnCacheChange(int kind,ulong id,ulong room) {
        if ((subscriptions & kind) == 0) return;
        Emit("client.changes",kind == 16384 ? "messageDelete" : "messageEdit",id.ToString(),room.ToString());
    }
}
