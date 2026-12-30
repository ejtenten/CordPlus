#pragma once

#include "uninstall.hpp"
#include "../runtime/manager.hpp"
#ifdef CP_IMAGE_BACKGROUND
#include "../background/scene.hpp"
#endif

extern "C" {
    void* SettingsFrame(void*, void*, Any*);
}

__declspec(noinline) static void optionRow(Div* body, Context* ctx, unsigned index) {
    const auto& spec = options[index];
    bool enabled = !Plugins.disabled[index];
    Switch seed, option;
    MakeSwitch(&seed, spec.id, spec.idSize, enabled);
    SharedString title = {24, spec.title, spec.titleSize};
    SetTitle(&option, &seed, &title);
    // Encode the target in the action so the capture can retain its dialog revision.
    option.capture = capture(ctx, optionBase + index * 2 + !enabled);
    option.methods = Prefs.methods;
    Div row;
    SwitchDiv(&row, &option);
    fullWidth(&row);
    append(body, &row);
}

__declspec(noinline) static void optionBody(Div* body, Context* ctx, Panel panel) {
    stack(body, true, 16);
    auto style = DivStyle(body);
    length(style, Style::PaddingLeft, 20);
    length(style, Style::PaddingRight, 20);
    length(style, Style::PaddingBottom, 12);
    if (panel == Panel::Failure) {
        // Codes shared with PluginSession.RecordFailure. No exception text or user data crosses into GPUI.
        switch (Prefs.failure & 255) {
            case 1: sectionText(body, "Starting the plugin"); break;
            case 2: sectionText(body, "Handling an action"); break;
            case 3: sectionText(body, "Running a timer"); break;
            case 4: sectionText(body, "Checking a link"); break;
            case 5: sectionText(body, "Stopping the plugin"); break;
            case 6: sectionText(body, "Handling an event"); break;
            default: sectionText(body, "Running the plugin"); break;
        }
        switch (Prefs.failure >> 8) {
            case 1: sectionText(body, "The plugin exceeded its time limit.", true); break;
            case 2: sectionText(body, "The plugin process stopped unexpectedly.", true); break;
            case 3: sectionText(body, "The plugin returned invalid data.", true); break;
            default: sectionText(body, "The plugin could not finish this operation.", true); break;
        }
        return;
    }
    if (panel == Panel::Devices)
        sectionText(body, "Show device icons");
    else if (panel == Panel::Typing)
        sectionText(body, "Hide typing in");
    else
        sectionText(body, "Turn off reply mentions for");
    for (unsigned i = 0; i < optionCount; ++i)
        if (options[i].panel == panel) optionRow(body, ctx, i);
    if (Prefs.optionFailed) {
        Div notice;
        textRow(&notice, "Change not saved", "Check write access to CordPlus settings and try again.");
        append(body, &notice);
    }
}

__declspec(noinline) static void pluginDialog(Any* out, Context* ctx) {
    Panel panel = Panel(PromptOpen);
    auto title = panel == Panel::Failure ? literal("Plugin error")
                 : panel == Panel::Devices  ? literal("PlatformIndicators")
                 : panel == Panel::Typing ? literal("SilentTyping")
                                          : literal("NoReplyMention");
    Modal dialog, withBody;
    MakeModal(&dialog, &title);
    // Match the native confirmation dialog's 444 px width, with a custom
    // body and a single footer action. The Mana modal supplies theme colors.
    length(dialog.body, 0x90, 444, 1);
    configureDialog(dialog);
    Div body, row, footer;
    optionBody(&body, ctx, panel);
    ModalBody(&withBody, &dialog, &body);
    Button done;
    action(&done, ctx, dismissOptions, "cordplus-options-done", "Done");
    stack(&row, false, 0);
    AddButton(&footer, &row, &done);
    ModalFooter(&dialog, &withBody, &footer);
    ModalAny(out, &dialog, &SettingsLocation);
}

// Place the backdrop and dialog side by side in the hit-test tree. A click
// inside the dialog must never bubble to the cancellation action.
static void dialogLayer(Div* layer) {
    stack(layer, true, 0);
    auto style = DivStyle(layer);
    style[Style::Position] = Style::Absolute;
    style[Style::AlignItems] = style[Style::JustifyContent] = Style::Center;
    for (unsigned i = 0; i < 4; ++i)
        length(style, Style::Top + i * 8, 0);
}

__declspec(noinline) static void addBackdrop(Div* parent, Context* ctx, Action cancel) {
    Div layer, blocker, painted, target;
    dialogLayer(&layer);
    Occlude(&blocker, &layer);
    Hsla shade;
    Color(&shade, 0x00000099);
    Background(&painted, &blocker, &shade);
    auto id = literal("cordplus-dialog-backdrop");
    DivId(&target, &painted, id.text, id.size);
    PushClick(Interactivity(&target) + 0x2e8, capture(ctx, cancel), Prefs.methods);
    append(parent, &target);
}

extern "C" void* RenderFrame(void* out, void* theme, Any* content, Context* ctx) {
    // Keep only the entity key across frames. Switching settings instances
    // must discard pending dialogs, including after closing with Esc.
    bool removing = PromptOpen == Byte(Panel::Removal);
    bool sameFrame = Prefs.frame == ctx->entity && Prefs.generation == ctx->generation;
    if (!sameFrame || ShowPlugins != 1) Prefs.libraryRequested = false;
    if ((!sameFrame || ShowPlugins != 1) && Prefs.selectedCommand) clearSelection();
#ifdef CP_IMAGE_BACKGROUND
    if ((!sameFrame || ShowPlugins != 1) && Badges.view)
        Badges.view->preview.closed = Badges.view->editor;
#endif
    if (!sameFrame || ShowPlugins != (removing ? 2 : 1))
        PromptOpen = 0;
    Prefs.frame = ctx->entity;
    Prefs.generation = ctx->generation;
#ifndef CP_IMAGE_BACKGROUND
    if (!PromptOpen) return SettingsFrame(out, theme, content);
#endif

    Div frame, center, panel, shield;
    stack(&frame, true, 0);
    fullWidth(&frame);
    length(DivStyle(&frame), Style::Height, 1, 2);
#ifdef CP_IMAGE_BACKGROUND
    // Mark the start of settings in paint order. The workspace below it
    // keeps its wallpaper even while the settings layer is animating.
    Div tag, painted;
    stack(&tag, false, 0);
    auto corner = DivStyle(&tag);
    corner[Style::Position] = Style::Absolute;
    length(corner, Style::Top, 0);
    length(corner, Style::Left, 0);
    length(corner, Style::Width, 2);
    length(corner, Style::Height, 2);
    auto tint = settingsMarker();
    Background(&painted, &tag, &tint);
    append(&frame, &painted);
#endif
    PushChild(frame.data + 0x40, content);
#ifdef CP_IMAGE_BACKGROUND
    if (!PromptOpen) {
        Any page;
        IntoAny(&page, &frame);
        return SettingsFrame(out, theme, &page);
    }
#endif
    dialogLayer(&center);
    addBackdrop(&center, ctx, removing ? cancelRemoval : dismissOptions);
    Any modal, wrapped;
    if (removing)
        confirmation(&modal, ctx);
    else
        pluginDialog(&modal, ctx);
    stack(&panel, true, 0);
    PushChild(panel.data + 0x40, &modal);
    Occlude(&shield, &panel);
    append(&center, &shield);
    append(&frame, &center);
    IntoAny(&wrapped, &frame);
    return SettingsFrame(out, theme, &wrapped);
}
