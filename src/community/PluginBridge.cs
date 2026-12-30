using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using Windows.Media.Control;

internal static class PluginBridge {
    internal static readonly Dictionary<string,int> Behaviors = new Dictionary<string,int> {
        {"silentTyping",1},{"quietReplies",2},{"clockSeconds",4},{"imageZoom",8},
        {"deviceIndicators",16},{"retainDeleted",32},{"editHistory",64}
    };
    internal static bool Valid(CommunityPlugin p,string key,string value) {
        int flag, size;
        if (Behaviors.TryGetValue(key,out flag))
            return p.Allows(flag >= 32 ? "client.history" : "client.behavior") && (value == "true" || value == "false");
        if (!p.Allows("ui.styles")) return false;
        if (key == "buttons.size") return int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out size) && size >= 10 && size <= 32;
        if (key == "buttons.gap" || key == "buttons.padding" || key == "buttons.radius")
            return int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out size) &&
                size >= 0 && size <= (key == "buttons.padding" ? 12 : 24);
        return (key == "messages.color" || key == "messages.stripe" || key == "buttons.color" ||
            key == "buttons.background" || key == "buttons.hover" || key == "badges.color" || key == "badges.background") &&
            Regex.IsMatch(value,@"\A#[0-9a-fA-F]{6}\z");
    }
    internal static int Mask(CommunityPlugin p) {
        return (p.Allows("client.presence") ? 256 : 0) | (p.Allows("client.composer") ? 512|2048 : 0) |
            (p.Allows("client.relationships") ? 1024 : 0) | (p.Allows("client.members") ? 4096 : 0) |
            (p.Allows("client.account") ? 8192 : 0) | (p.Allows("client.changes") ? 16384|32768 : 0) |
            (p.Allows("client.media") ? 131072 : 0) | (p.Allows("client.reactions") ? 524288 : 0) |
            (p.Allows("client.replies") ? 1048576 : 0) | (p.Allows("client.channelInfo") ? 2097152 : 0) |
            (p.Allows("client.actions") ? 4194304 : 0);
    }
    internal static int Placement(string name) {
        switch(name) {
            case "profile": return 4;
            case "members": case "userMenu": return 8;
            case "message": return 16;
            case "messageMenu": return 32;
            case "settings": return 128;
            case "direct": return 256;
            case "author": return 512;
            default: return 0;
        }
    }
}

internal sealed partial class PluginSession {
    const int Bridge = BadgeView.Bridge;
    readonly Dictionary<int,Binding> nativeBindings = new Dictionary<int,Binding>();
    int nextToken;
    uint signalSequence;
    readonly HashSet<ulong> seenMembers = new HashSet<ulong>();
    ulong lastAccount;
    int lastStatus = -1;
    long nextMedia;
    bool readingMedia;
    string mediaTrack;
    int playback;

    void PublishFilters() {
        int active = 0;
        foreach (var script in scripts) if (script != null) {
            if (script.UsesLinks) active |= 1;
            if (script.Transforms) active |= 2;
        }
        view.Write(Base,active);
    }

    ulong Transform(byte[] buffer,int length) {
        string original = CommunityPlugin.Utf8.GetString(buffer,0,length);
        string text = original;
        long start = elapsed.ElapsedMilliseconds;
        for (int i=0;i<scripts.Length && elapsed.ElapsedMilliseconds-start < 20;++i) {
            var script = Volatile.Read(ref scripts[i]);
            if (script == null || !script.Transforms) continue;
            try {
                string result = script.Transform(text);
                if (!String.IsNullOrWhiteSpace(result) && CommunityPlugin.Utf8.GetByteCount(result) <= length)
                    text = result;
            } catch (Exception ex) {
                int slot = i;
                dispatcher.BeginInvoke(new Action(() => DisableFailed(slot,script,"beforeSend",ex)));
            }
        }
        return text == original ? 0 : (ulong)CommunityPlugin.Utf8.GetBytes(text,0,text.Length,buffer,0);
    }

    void ClearBridge() {
        bindings.Clear();
        ResetCommands();
        view.Write(Bridge+28,0);
        for (int i=0;i<32;i+=4) view.Write(BadgeView.Styles+i,0);
        for (int pos=8;pos<28;pos+=4) view.Write(Bridge+pos,0);
    }

    void PublishBridge() {
        int behavior=0, size=16, padding=0, gap=5, radius=0, placements=0;
        uint background=0, hover=0, badgeColor=0, badgeBackground=0;
        uint text=0, stripe=0, accent=0;
        foreach (var script in scripts) {
            if (script == null) continue;
            foreach (var pair in script.Preferences) {
                int bit;
                if (PluginBridge.Behaviors.TryGetValue(pair.Key,out bit)) {
                    if (pair.Value == "true") behavior |= bit;
                } else if (pair.Key == "buttons.size") size = int.Parse(pair.Value);
                else if (pair.Key == "buttons.padding") padding = int.Parse(pair.Value);
                else if (pair.Key == "buttons.gap") gap = int.Parse(pair.Value);
                else if (pair.Key == "buttons.radius") radius = int.Parse(pair.Value);
                else {
                    uint rgba = uint.Parse(pair.Value.Substring(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture)*256+255;
                    if (pair.Key == "messages.color") text = rgba;
                    if (pair.Key == "messages.stripe") stripe = rgba;
                    if (pair.Key == "buttons.color") accent = rgba;
                    if (pair.Key == "buttons.background") background = rgba;
                    if (pair.Key == "buttons.hover") hover = rgba;
                    if (pair.Key == "badges.color") badgeColor = rgba;
                    if (pair.Key == "badges.background") badgeBackground = rgba;
                }
            }
        }
        uint revision = view.ReadUInt32(Bridge+4) & ~1u;
        view.Write(Bridge+4,revision+1);
        Thread.MemoryBarrier();
        view.Write(Bridge+8,behavior);
        view.Write(Bridge+12,text);
        view.Write(Bridge+16,stripe);
        view.Write(Bridge+20,accent);
        view.Write(Bridge+24,size);
        nativeBindings.Clear();
        foreach (var b in bindings) {
            int place = PluginBridge.Placement(b.Item.placement);
            if (place == 0 || nativeBindings.Count >= 64) continue;
            if (b.Token == 0) b.Token = ++nextToken;
            int pos = BadgeView.Actions + nativeBindings.Count*128;
            var bytes = CommunityPlugin.Utf8.GetBytes(b.Item.label);
            if (bytes.Length > 104) continue;
            view.Write(pos,b.Item.value == null ? 0UL : ulong.Parse(b.Item.value));
            view.Write(pos+8,b.Token);
            view.Write(pos+12,place);
            placements |= place;
            int icon = b.Item.icon == "star" ? 1 : b.Item.icon == "settings" ? 2 : 0;
            view.Write(pos+16,b.Item.type == "badge" ? icon | int.MinValue : icon);
            view.Write(pos+20,bytes.Length);
            view.WriteArray(pos+24,bytes,0,bytes.Length);
            nativeBindings.Add(b.Token,b);
        }
        const int styles = BadgeView.Styles;
        view.Write(styles,placements);
        view.Write(styles+4,background);
        view.Write(styles+8,hover);
        view.Write(styles+12,padding);
        view.Write(styles+16,radius);
        view.Write(styles+20,gap);
        view.Write(styles+24,badgeColor);
        view.Write(styles+28,badgeBackground);
        view.Write(Bridge+28,nativeBindings.Count);
        Thread.MemoryBarrier();
        view.Write(Bridge+4,revision+2);
    }

    void ReadSignals() {
        uint end = view.ReadUInt32(Bridge);
        if (unchecked(end-signalSequence)>256) signalSequence = unchecked(end-256);
        while (signalSequence != end) {
            uint seq = ++signalSequence;
            int pos = Bridge + 32 + (int)(seq%256)*32;
            if (view.ReadUInt64(pos) != 2UL*seq) continue;
            Thread.MemoryBarrier();
            ulong id = view.ReadUInt64(pos+8), context = view.ReadUInt64(pos+16);
            int kind = view.ReadInt32(pos+24), data = view.ReadInt32(pos+28);
            Thread.MemoryBarrier();
            if ((subscriptions & kind)==0 || view.ReadUInt64(pos)!=2UL*seq) continue;
            string key = id == 0 ? null : id.ToString();
            string other = context == 0 ? null : context.ToString();
            switch (kind) {
                case 256: Emit("client.presence","presenceUpdate",key,null,null,data,other); break;
                case 512: Emit("client.composer","typingStart",key,key); break;
                case 1024: Emit("client.relationships","relationshipUpdate",key,null,null,data); break;
                case 2048: Emit("client.composer","messageSend",null,null,null,data); break;
                case 4096:
                    if (seenMembers.Count >= 4096) seenMembers.Clear();
                    if (seenMembers.Add(id)) Emit("client.members","memberVisible",key);
                    break;
                case 8192:
                    if (lastAccount == id && lastStatus == data) break;
                    lastAccount = id;
                    lastStatus = data;
                    Emit("client.account","accountChange",key,null,null,data);
                    break;
                case 16384: Emit("client.changes","messageDelete",key,other,null,data); break;
                case 32768: Emit("client.changes","messageEdit",key,other); break;
                case 524288: Emit("client.reactions","reactionBarChange",key,null,null,data); break;
                case 1048576: Emit("client.replies","replyStart",key,null,null,data); break;
                case 2097152: Emit("client.channelInfo","channelInfo",key,key,null,data); break;
                case 4194304: Emit("client.actions",data >= 256 ? "messageCommand" : "messageAction",key,other,null,data & 255); break;
                case 65536:
                    Binding b;
                    if (nativeBindings.TryGetValue(data,out b) && b.Item.type != "badge" && (b.Item.value == null || b.Item.value == key))
                        InvokeBinding(b,key ?? "");
                    break;
            }
        }
    }

    void SendPeer(int source,CommunityScript sender,PluginControl request) {
        if (elapsed.ElapsedMilliseconds < sender.NextPeer) return;
        sender.NextPeer = elapsed.ElapsedMilliseconds+100;
        int target = Array.FindIndex(plugins,p => p != null && p.Id == request.key);
        if (target < 0 || target == source || scripts[target] == null || !plugins[target].Allows("plugins.share")) return;
        Deliver(target,scripts[target],"client",0,new EventData {
            name="pluginMessage",id=plugins[source].Id,text=request.value
        }.Encode());
    }

    async void ReadMedia() {
        readingMedia = true;
        try {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager.GetCurrentSession();
            string track = "";
            int status = 0;
            if (session != null) {
                var props = await session.TryGetMediaPropertiesAsync();
                track = session.SourceAppUserModelId + "\n" + props.Artist + "\n" + props.Title;
                status = (int)session.GetPlaybackInfo().PlaybackStatus;
            }
            if ((subscriptions & 131072) == 0 || (track == mediaTrack && playback == status)) return;
            playback = status;
            mediaTrack = track;
            Emit("client.media","activityUpdate",null,null,track,status);
        } catch (Exception) { /* Older Windows builds may not expose media sessions. */ }
        finally { readingMedia = false; }
    }

    async void ControlMedia(CommunityScript sender,string action) {
        if (elapsed.ElapsedMilliseconds < sender.NextMedia) return;
        sender.NextMedia = elapsed.ElapsedMilliseconds + 500;
        try {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager.GetCurrentSession();
            if (session == null || sender.Cancellation.IsCancellationRequested) return;
            switch (action) {
                case "play": await session.TryPlayAsync(); break;
                case "pause": await session.TryPauseAsync(); break;
                case "next": await session.TrySkipNextAsync(); break;
                case "previous": await session.TrySkipPreviousAsync(); break;
            }
        } catch (Exception) { /* A session may disappear between lookup and action. */ }
    }
}
