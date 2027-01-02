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
    auto title = panel == Panel::Devices  ? literal("PlatformIndicators")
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

// Sibling hitboxes keep clicks inside the modal from bubbling to the backdrop.
__declspec(noinline) static void dialogLayers(Div* scrim, Context* ctx, Any* modal, bool removing) {
    Div base, identified, panel, shield;
    stack(&base, false, 0);
    auto style = DivStyle(&base);
    style[Style::Position] = Style::Absolute;
    for (unsigned i = 0; i < 4; ++i)
        length(style, Style::Top + i * 8, 0);
    static constexpr char id[] = "cordplus-dismiss-backdrop";
    DivId(&identified, &base, id, sizeof(id) - 1);
    auto click = capture(ctx, removing ? cancelRemoval : dismissOptions);
    PushClick(Interactivity(&identified) + 0x2e8, click, Prefs.methods);
    append(scrim, &identified);
    stack(&panel, true, 0);
    PushChild(panel.data + 0x40, modal);
    Occlude(&shield, &panel);
    append(scrim, &shield);
}

extern "C" void* RenderFrame(void* out, void* theme, Any* content, Context* ctx) {
    // Keep only the entity key across frames. Switching settings instances
    // must discard pending dialogs, including after closing with Esc.
    bool removing = PromptOpen == Byte(Panel::Removal);
    bool sameFrame = Prefs.frame == ctx->entity && Prefs.generation == ctx->generation;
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

    Div frame, center, blocker, scrim;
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
    stack(&center, true, 0);
    auto style = DivStyle(&center);
    style[Style::Position] = Style::Absolute; // absolute within the settings frame, outside the scroller
    style[Style::AlignItems] = style[Style::JustifyContent] = Style::Center;
    for (unsigned i = 0; i < 4; ++i)
        length(style, Style::Top + i * 8, 0);
    Occlude(&blocker, &center);
    Hsla shade;
    Color(&shade, 0x00000099);
    Background(&scrim, &blocker, &shade);
    Any modal, wrapped;
    if (removing)
        confirmation(&modal, ctx);
    else
        pluginDialog(&modal, ctx);
    dialogLayers(&scrim, ctx, &modal, removing);
    append(&frame, &scrim);
    IntoAny(&wrapped, &frame);
    return SettingsFrame(out, theme, &wrapped);
}
