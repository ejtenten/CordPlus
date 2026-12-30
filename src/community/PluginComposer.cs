using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Interop;

// Drafts are read only for explicit, authorized actions. Slash commands never inspect the edit control.
internal static class PluginComposer {
    internal const int DraftLimit = 4096;
    static bool Eligible(AutomationElement field,int pid) {
        if (field == null) return false;
        var info = field.Current;
        return info.ProcessId == pid && info.AutomationId == "chat-composer" &&
            info.ControlType == ControlType.Edit && !info.IsPassword && info.IsEnabled && !info.IsOffscreen;
    }

    internal static string Draft(IntPtr owner,int pid) {
        var root = AutomationElement.FromHandle(owner);
        if (root.Current.ProcessId != pid) return null;
        var field = root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty,"chat-composer"));
        if (!Eligible(field,pid)) return null;
        var range = ((TextPattern)field.GetCurrentPattern(TextPattern.Pattern)).DocumentRange;
        string text = range.GetText(DraftLimit+1);
        return text != null && text.Length <= DraftLimit ? text : null;
    }

}

internal sealed partial class PluginSession {
    const int Commands = BadgeView.Commands;
    readonly List<Binding> commandEntries = new List<Binding>();
    uint commandRevision;

    void PublishCommands(bool reset = false) {
        var next = bindings.FindAll(b => b.Item.placement == "command");
        // Adding a button must not invalidate an in-progress command. Bindings
        // are append-only and an instance replacement always has a new script.
        if (!reset && next.Count == commandEntries.Count) {
            bool same = true;
            for (int i=0; i<next.Count; ++i) {
                var old = commandEntries[i];
                if (old.Script != next[i].Script || old.Index != next[i].Index || old.Item != next[i].Item) {
                    same = false;
                    break;
                }
            }
            if (same) {
                commandEntries.Clear();
                commandEntries.AddRange(next);
                return;
            }
        }
        uint revision = view.ReadUInt32(Commands) & ~1u;
        view.Write(Commands,revision+1);
        Thread.MemoryBarrier();
        commandEntries.Clear();
        foreach (var b in next) {
            // PluginControl checks the commands grant and ASCII names (1-31 bytes).
            var name = CommunityPlugin.Utf8.GetBytes(b.Item.key);
            int pos = BadgeView.CommandEntries+commandEntries.Count*40;
            view.Write(pos,b.Slot);
            view.Write(pos+4,name.Length);
            view.WriteArray(pos+8,name,0,name.Length);
            commandEntries.Add(b);
        }
        view.Write(Commands+4,commandEntries.Count);
        commandRevision = revision == 0xfffffffeu ? 2 : revision+2;
        Thread.MemoryBarrier();
        view.Write(Commands,commandRevision);
    }

    void ResetCommands() {
        PublishCommands(true);
        // The mapping survives helper restarts, including an interrupted copy.
        view.WriteArray(Commands+32,new byte[4096],0,4096);
        Thread.MemoryBarrier();
        view.Write(Commands+12,view.ReadUInt32(Commands+8));
    }

    // UTF-8 raw argument followed by (option index, uint16 byte count, UTF-8)
    // records. Only the host inserts separators into the private worker call.
    static string CommandArguments(PluginControl command,byte[] buffer,int length,int end) {
        string raw = CommunityPlugin.Utf8.GetString(buffer,0,length);
        if (raw.Length > 1024 || raw.IndexOf('\0') >= 0) return null;
        var options = command.parameters;
        if (options == null || options.Length == 0) return length == end ? raw : null;
        var result = new StringBuilder(raw);
        int seen = 0, units = raw.Length;
        for (int pos=length;pos<end;) {
            if (end-pos < 3) return null;
            int index = buffer[pos++], bytes = buffer[pos++] | (buffer[pos++] << 8);
            if (index >= options.Length || (seen & (1 << index)) != 0 || bytes > end-pos) return null;
            string value = CommunityPlugin.Utf8.GetString(buffer,pos,bytes);
            units += value.Length;
            if (units > 1024 || value.IndexOf('\0') >= 0 || !options[index].Accepts(value)) return null;
            seen |= 1 << index;
            result.Append('\0').Append(index.ToString(CultureInfo.InvariantCulture)).Append('\0').Append(value);
            pos += bytes;
        }
        for (int i=0;i<options.Length;++i)
            if (options[i].required && (seen & (1 << i)) == 0) return null;
        return result.ToString();
    }

    void InvokeCommand(uint revision,int index,string args) {
        if (revision != commandRevision || view.ReadUInt32(Commands) != revision ||
            !CurrentAccount(accountGeneration) || stop.WaitOne(0) || index < 0 || index >= commandEntries.Count) return;
        var selected = commandEntries[index];
        var script = selected.Script;
        if (scripts[selected.Slot] != script || !plugins[selected.Slot].Allows("commands")) return;
        if (!script.Busy) InvokeBinding(selected,args);
        else if (script.Queue.Count < 64)
            script.Queue.Enqueue(() => InvokeCommand(revision,index,args));
    }

    void ReadCommand() {
        uint submitted = view.ReadUInt32(Commands+8);
        if (submitted == view.ReadUInt32(Commands+12)) return;
        Thread.MemoryBarrier();
        uint revision = view.ReadUInt32(Commands+16);
        int index = view.ReadInt32(Commands+20);
        string args = null;
        var buffer = new byte[4096];
        try {
            int length = view.ReadInt32(Commands+24);
            int extra = view.ReadInt32(Commands+28);
            if (revision != commandRevision || index < 0 || index >= commandEntries.Count ||
                length < 0 || length > buffer.Length || extra < 0 || extra > buffer.Length-length) return;
            var selected = commandEntries[index];
            if (!plugins[selected.Slot].Allows("commands")) return;
            view.ReadArray(Commands+32,buffer,0,length+extra);
            args = CommandArguments(selected.Item,buffer,length,length+extra);
        } catch (System.Text.DecoderFallbackException) { return; }
        finally {
            Array.Clear(buffer,0,buffer.Length);
            view.WriteArray(Commands+32,buffer,0,buffer.Length);
            Thread.MemoryBarrier();
            view.Write(Commands+12,submitted);
        }
        if (args != null) InvokeCommand(revision,index,args);
    }

    Task<string> draftRead;

    async void ReadDraft(int slot,CommunityScript script,PluginControl request,bool deliberate) {
        string reply = "-Use a plugin button or command with an available chat draft.";
        ulong generation = accountGeneration;
        try {
            if (deliberate && plugins[slot].Allows("client.drafts") && (draftRead == null || draftRead.IsCompleted)) {
                var owner = OwnerWindow();
                var front = GetForegroundWindow();
                if (owner != IntPtr.Zero && !IsIconic(owner) && (front == owner || BarOwnsFocus(front) ||
                    (window != null && new WindowInteropHelper(window).Handle == front))) {
                    var read = draftRead = Task.Run(() => PluginComposer.Draft(owner,pid));
                    if (await Task.WhenAny(read,Task.Delay(1000)) == read) {
                        var text = await read;
                        if (text != null && CurrentAccount(generation)) reply = "+"+text;
                    }
                }
            }
        } catch (Exception) { /* UI Automation may be unavailable on this build. */ }
        if (!stop.WaitOne(0) && scripts[slot] == script)
            Deliver(slot,script,"response",int.Parse(request.key),reply,generation);
    }
}
