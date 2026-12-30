using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

// Commands run only after an explicit selection. The mailbox never reads the chat
// composer. A selection identifies one registration even for duplicate names.
internal sealed partial class PluginSession {
    const int Commands = BadgeView.Commands;
    readonly byte[] commandBytes = new byte[4096];
    List<Binding> commandEntries = new List<Binding>();
    uint commandRevision;
    long commandAccount;

    void PublishCommands(bool reset = false) {
        var next = bindings.FindAll(b => b.Item.placement == "command");
        if (!reset && System.Linq.Enumerable.SequenceEqual(next,commandEntries)) return;
        uint previous = view.ReadUInt32(Commands) & ~1u;
        view.Write(Commands,previous+1);
        Thread.MemoryBarrier();
        if (reset) {
            commandAccount = view.ReadInt64(BadgeView.AccountGeneration);
            ClearCommand(view.ReadUInt32(Commands+8));
        }
        for (int i=0; i<next.Count; ++i) {
            var name = CommunityPlugin.Utf8.GetBytes(next[i].Item.key);
            int pos = BadgeView.CommandEntries+i*40;
            view.Write(pos,next[i].Slot);
            view.Write(pos+4,name.Length);
            view.WriteArray(pos+8,name,0,name.Length);
        }
        commandEntries = next;
        view.Write(Commands+4,next.Count);
        commandRevision = previous == 0xfffffffeu ? 2 : previous+2;
        Thread.MemoryBarrier();
        view.Write(Commands,commandRevision);
    }

    void ClearCommand(uint sequence) {
        Array.Clear(commandBytes,0,commandBytes.Length);
        view.WriteArray(Commands+32,commandBytes,0,commandBytes.Length);
        Thread.MemoryBarrier();
        view.Write(Commands+12,sequence);
    }

    void PollCommands() {
        uint sequence = view.ReadUInt32(Commands+8);
        if (sequence == view.ReadUInt32(Commands+12)) return;
        Thread.MemoryBarrier();
        try {
            uint revision = view.ReadUInt32(Commands+16);
            int index = view.ReadInt32(Commands+20), length = view.ReadInt32(Commands+24);
            if (index < 0 || index >= commandEntries.Count || revision != commandRevision ||
                length < 0 || length > commandBytes.Length || view.ReadInt32(Commands+28) != 0) return;
            view.ReadArray(Commands+32,commandBytes,0,length);
            InvokeCommand(revision,index,CommunityPlugin.Utf8.GetString(commandBytes,0,length));
        } catch (DecoderFallbackException) {
            // An invalid input is not a script failure.
        } finally { ClearCommand(sequence); }
    }

    void InvokeCommand(uint revision,int index,string text) {
        if (revision != commandRevision || view.ReadUInt32(Commands) != revision ||
            view.ReadInt64(BadgeView.AccountGeneration) != commandAccount || (commandAccount & 1) != 0 ||
            stop.WaitOne(0)) return;
        var b = commandEntries[index];
        if (scripts[b.Slot] != b.Script || !plugins[b.Slot].Allows("commands")) return;
        if (b.Script.Busy) {
            if (b.Script.Queue.Count < 64) b.Script.Queue.Enqueue(() => InvokeCommand(revision,index,text));
            return;
        }
        InvokeBinding(b,text);
    }
}
