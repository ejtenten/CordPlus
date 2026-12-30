using System;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;
using System.Threading;

// One writer per direction. The helper owns registrations, GPUI owns the click ring.
// Keep the layout aligned with native/runtime/actions.hpp and the plugin bridge.
internal sealed class NativeActions {
    internal const int Click = 65536;
    internal static int Placement(string name) {
        switch (name) {
            case "profile": return 4;
            case "members": case "userMenu": return 8;
            case "message": return 16;
            case "messageMenu": return 32;
            case "settings": return 128;
            case "chat": case "header": case "sidebar": case "channels": return 2048;
            case "direct": return 256;
            case "author": return 512;
            case "messageStyle": return 1024;
            default: return 0;
        }
    }

    const int Bridge = BadgeView.Bridge;
    readonly MemoryMappedViewAccessor view;
    uint sequence;
    long generation;
    int token;
    internal NativeActions(MemoryMappedViewAccessor view) {
        this.view = view;
        sequence = view.ReadUInt32(Bridge);
        generation = view.ReadInt64(BadgeView.AccountGeneration);
        // A restarted supervisor must never reuse a token held by an old native control.
        token = view.ReadInt32(Bridge+8);
    }

    internal void Begin() {
        view.Write(Bridge+4,view.ReadUInt32(Bridge+4) | 1u);
        Thread.MemoryBarrier();
        view.Write(Bridge+28,0);
    }
    internal int Add(int index, PluginControl item, int previous) {
        int place = Placement(item.placement);
        if (place == 0 || index >= 64 || item.hidden) return 0;
        if (previous == 0 && token == int.MaxValue) return 0;
        int key = previous != 0 ? previous : ++token;
        int pos = BadgeView.Actions + index * 128;
        view.Write(pos,item.value == null ? 0UL : ulong.Parse(item.value));
        view.Write(pos+8,key);
        view.Write(pos+12,place);
        if (item.type == "patch") {
            int flags = (item.hideQuickReactions ? 1 : 0) | (item.hideDelete ? 2 : 0) | (item.hideMore ? 4 : 0);
            view.Write(pos+16,flags);
            view.Write(pos+20,8);
            view.Write(pos+24,Color(item.color));
            view.Write(pos+28,Color(item.stripe));
            return key;
        }
        var bytes = CommunityPlugin.Utf8.GetBytes(item.Caption);
        view.Write(pos+16,item.type == "badge" ? int.MinValue : 0);
        view.Write(pos+20,bytes.Length);
        view.WriteArray(pos+24,bytes,0,bytes.Length);
        return key;
    }
    static uint Color(string hex) {
        return hex == null ? 0u : (Convert.ToUInt32(hex.Substring(1),16) << 8) | 255u;
    }
    internal void End(int count, int placements) {
        view.Write(Bridge+8,token);
        view.Write(BadgeView.Styles,placements);
        view.Write(Bridge+28,count);
        Thread.MemoryBarrier();
        view.Write(Bridge+4,unchecked(view.ReadUInt32(Bridge+4)+1));
    }

    internal bool AccountChanged() {
        long current = view.ReadInt64(BadgeView.AccountGeneration);
        if (generation == current || (current & 1) != 0) return false;
        generation = current;
        Thread.MemoryBarrier();
        sequence = view.ReadUInt32(BadgeView.AccountSignals);
        return true;
    }

    internal void Poll(Action<int,ulong> click,Action<int,ulong,ulong> change) {
        uint end = view.ReadUInt32(Bridge);
        if (unchecked(end-sequence) > 256) sequence = unchecked(end-256);
        while (sequence != end) {
            uint seq = unchecked(++sequence);
            int pos = Bridge + 32 + (int)(seq % 256)*32;
            if (view.ReadUInt64(pos) != 2UL*seq) continue;
            Thread.MemoryBarrier();
            ulong target = view.ReadUInt64(pos+8);
            ulong channel = view.ReadUInt64(pos+16);
            int kind = view.ReadInt32(pos+24), key = view.ReadInt32(pos+28);
            Thread.MemoryBarrier();
            if (view.ReadUInt64(pos) != 2UL*seq || view.ReadInt64(BadgeView.AccountGeneration) != generation) continue;
            if (kind == Click) click(key,target);
            else if ((kind == 16384 || kind == 32768) && target != 0) change(kind,target,channel);
        }
    }
}

internal sealed partial class PluginSession {
    NativeActions actions;
    readonly Dictionary<int,Binding> registeredActions = new Dictionary<int,Binding>();

    void PublishActions() {
        var ordered = bindings.FindAll(b => NativeActions.Placement(b.Item.placement) != 0 && !b.Item.hidden);
        ordered.Sort((a,b) => {
            int order = b.Item.priority.CompareTo(a.Item.priority);
            if (order != 0) return order;
            return a.Slot != b.Slot ? a.Slot.CompareTo(b.Slot) : a.Index.CompareTo(b.Index);
        });
        registeredActions.Clear();
        int placements = 0;
        actions.Begin();
        foreach (var b in ordered) {
            b.Token = actions.Add(registeredActions.Count,b.Item,b.Token);
            if (b.Token == 0) continue;
            registeredActions.Add(b.Token,b);
            placements |= NativeActions.Placement(b.Item.placement);
        }
        actions.End(registeredActions.Count,placements);
    }

    void OnNativeAction(int key,ulong target) {
        Binding b;
        if (!registeredActions.TryGetValue(key,out b) || b.Item.type != null ||
            (target == 0) != (b.Item.placement == "settings" || NativeActions.Placement(b.Item.placement) == 2048) ||
            (b.Item.value != null && b.Item.value != target.ToString())) return;
        InvokeBinding(b,target == 0 ? "" : target.ToString());
    }
}
