#pragma once

#include "controls.hpp"
#include "../badges/presence.hpp"

// The input belongs to one explicitly selected registration. Don't retain a
// draft when the owning script, account or settings window changes.
static void clearSelection() {
    if (Prefs.arguments.app) ReleaseField(&Prefs.arguments.field);
    Prefs.arguments.app = nullptr;
    Prefs.selectedCommand = 0;
    ++Prefs.commandEpoch;
}

static void commandClick(Capture* item, void* app) {
    auto view = Badges.view;
    if (!view || ShowPlugins != 1 || PromptOpen || item->prompt != Prefs.commandEpoch ||
        view->accountGeneration != Prefs.commandAccount ||
        view->commands.revision != Prefs.commandRevision) return;
    if (item->index < commandBack) {
        LocalCommand cmd;
        if (Prefs.selectedCommand || !view->commands.read(Prefs.commandRevision,item->index-selectCommand,cmd)) return;
        Prefs.selectedCommand = item->index-selectCommand+1;
    } else if (item->index == commandNext && Prefs.commandPage < 63) {
        ++Prefs.commandPage;
    } else if (item->index == commandBack && Prefs.commandPage) {
        --Prefs.commandPage;
    } else if (item->index == commandCancel || item->index == commandRun) {
        if (!Prefs.selectedCommand || !app || Prefs.arguments.app != app) return;
        if (item->index == commandRun) {
            Query args = fieldValue(Prefs.arguments);
            if (args.size > 4096 || !view->commands.submit(Prefs.commandRevision,Prefs.selectedCommand-1,
                                                        args.text,unsigned(args.size))) return;
        }
        clearSelection();
    } else return;
    ++Prefs.commandEpoch;
    Notify(app,item->entity,item->generation);
}

template<Word N, Word M>
__declspec(noinline) static void localButton(Div* row, Context* ctx, Action index, const char (&id)[N], const char (&label)[M]) {
    Button button;
    action(&button,ctx,index,id,label);
    button.variant = index == commandRun ? 0 : 1;
    button.capture->value.prompt = Prefs.commandEpoch;
    Div result;
    AddButton(&result,row,&button);
    *row = result;
}

// Native C+ tile. Both the label and background use the current GPUI renderer.
__declspec(noinline) static void commandMark(Div* row) {
    Div tile, mark, painted;
    stack(&tile,false,0);
    auto style = DivStyle(&tile);
    style[Style::AlignItems] = style[Style::JustifyContent] = Style::Center;
    length(style,Style::Width,28);
    length(style,Style::Height,28);
    for (unsigned i = 0; i < 4; ++i) length(style,Style::CornerRadii + 8*i,8);
    auto name = literal("C⁺");
    Label label;
    MakeLabel(&label,0x05,&name,&SettingsLocation);
    label.tone = 10;
    label.rgba = 0xffffffff;
    AddLabel(&mark,&tile,&label);
    Hsla fill;
    Color(&fill,0xe3382eff);
    Background(&painted,&mark,&fill);
    append(row,&painted);
}

struct CommandKeys {
    char keys[16][12] = {};
    constexpr CommandKeys() {
        for (unsigned i = 0; i < 16; ++i) {
            for (unsigned j = 0; j < 7; ++j) keys[i][j] = "cp-cmd-"[j];
            keys[i][7] = char('0' + i/10);
            keys[i][8] = char('0' + i%10);
        }
    }
};
static constexpr CommandKeys commandKeys;

__declspec(noinline) static void commandRow(Div* parent, Context* ctx, const LocalCommand& cmd,
                                            SharedString owner, unsigned index, unsigned position) {
    Div row, text;
    stack(&row,false,10);
    fullWidth(&row);
    DivStyle(&row)[Style::AlignItems] = Style::Center;
    commandMark(&row);
    char title[32];
    title[0] = '/';
    for (unsigned j = 0; j < cmd.length; ++j) title[j+1] = cmd.name[j];
    SharedString name;
    MakeString(&name,title,cmd.length+1);
    TextBlock(&text,&name,&owner);
    grow(&text);
    append(&row,&text);
    if (!Prefs.selectedCommand) {
        Button button;
        auto label = literal("Select");
        MakeButton(&button,commandKeys.keys[position],9,&label);
        button.variant = 1;
        button.capture = capture(ctx,selectCommand+index);
        button.capture->value.prompt = Prefs.commandEpoch;
        button.methods = Prefs.methods;
        Div result;
        AddButton(&result,&row,&button);
        append(parent,&result);
    } else append(parent,&row);
}

__declspec(noinline) static void localCommands(Div* parent, Context* ctx, void* window, Query query) {
    auto view = Badges.view;
    if (!view) return;
    auto& commands = view->commands;
    unsigned revision = commands.revision;
    Word account = view->accountGeneration;
    if ((revision & 1) || (account & 1)) return;
    if (Prefs.commandRevision != revision || Prefs.commandAccount != account ||
        (Prefs.arguments.app && (Prefs.arguments.window != window || Prefs.arguments.app != ctx->app))) {
        clearSelection();
        Prefs.commandPage = 0;
        Prefs.commandRevision = revision;
        Prefs.commandAccount = account;
    }
    unsigned count = commands.count;
    if (!count || count > 1024) return;
    if (query.size && query.text[0] == '/') { ++query.text; --query.size; }
    Word filter = 0;
    for (Word i = 0; i < query.size; ++i) filter = filter*31 + Byte(query.text[i]);
    if (filter != Prefs.commandFilter) {
        Prefs.commandFilter = filter;
        Prefs.commandPage = 0;
        ++Prefs.commandEpoch;
    }
    unsigned skip = Prefs.commandPage*16, shown = 0;
    bool more = false;
    for (unsigned i = 0; i < count; ++i) {
        if (Prefs.selectedCommand && Prefs.selectedCommand != i+1) continue;
        LocalCommand cmd;
        if (!commands.read(revision,i,cmd)) continue;
        auto& card = view->community.cards[cmd.slot];
        if ((card.flags & 3) != 3) continue;
        Word n = 0;
        while (n < sizeof(card.name) && card.name[n]) ++n;
        SharedString owner = {24,const_cast<const char*>(card.name),n};
        if (!Prefs.selectedCommand) {
            if (!query.matches(cmd.name,cmd.length) && !query.matches(owner.text,owner.size)) continue;
            if (skip) { --skip; continue; }
            if (shown == 16) { more = true; break; }
        }
        if (!shown) sectionText(parent,"Local commands");
        commandRow(parent,ctx,cmd,owner,i,shown++);
    }
    if (!shown) return;
    Div buttons;
    stack(&buttons,false,8);
    if (Prefs.selectedCommand) {
        addField(parent,ctx,window,Prefs.arguments,true);
        if (fieldValue(Prefs.arguments).size > 4096)
            sectionText(parent,"Arguments exceed 4096 UTF-8 bytes.",true);
        else localButton(&buttons,ctx,commandRun,"cp-run","Run locally");
        localButton(&buttons,ctx,commandCancel,"cp-cancel","Cancel");
    } else {
        if (Prefs.commandPage) localButton(&buttons,ctx,commandBack,"cp-prev","Previous");
        if (more) localButton(&buttons,ctx,commandNext,"cp-next","Next");
        if (!more && !Prefs.commandPage) return;
    }
    append(parent,&buttons);
}
