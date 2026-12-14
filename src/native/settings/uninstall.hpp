#pragma once

#include "controls.hpp"
#include "../gpui/click.hpp"
#include "../gpui/widgets.hpp"

struct alignas(8) Modal {
    Byte body[0x3d8];
};

extern "C" {
    void ConfirmRow(Any*, unsigned, SharedString*, SharedString*, Byte, void*);
    void ConfirmModal(Modal*, SharedString*, Any*, Button*, Button*);
    void ModalAny(Any*, Modal*, const void*);
    void* SettingsFrame(void*, void*, Any*);
}

template <Word N, Word M>
static void consequence(Any* row, void* app, unsigned glyph, const char (&name)[N], const char (&body)[M],
                        bool last = false) {
    auto title = literal(name);
    auto detail = literal(body);
    ConfirmRow(row, glyph, &title, &detail, last, app);
}

// Phoenix's block confirmation layout owns exactly three rows and two
// actions. All content and callbacks are specific to CordPlus.
__declspec(noinline) static void confirmation(Any* out, Context* ctx) {
    Any rows[3];
    consequence(&rows[0], ctx->app, 0x286, "Restore Discord", "CordPlus and its plugins will be removed.");
    consequence(&rows[1], ctx->app, 0x27f, "Delete plugin settings",
                "Your Discord account and messages will stay intact.");
    consequence(&rows[2], ctx->app, 0x20e, "Restart Discord", "Save your work before continuing.", true);
    Button cancel, confirm;
    action(&cancel, ctx, cancelRemoval, "cordplus-cancel", "Cancel");
    action(&confirm, ctx, confirmRemoval, "cordplus-confirm", "Uninstall");
    auto title = literal("Uninstall CordPlus?");
    Modal dialog;
    ConfirmModal(&dialog, &title, rows, &cancel, &confirm);
    ModalAny(out, &dialog, &SettingsLocation);
}

extern "C" void* RenderFrame(void* out, void* theme, Any* content, Context* ctx) {
    // Keep only the entity key across frames. Switching settings instances
    // must discard pending confirmation, including after closing with Esc.
    if (Prefs.frame != ctx->entity || Prefs.generation != ctx->generation || ShowPlugins != 2) PromptOpen = 0;
    Prefs.frame = ctx->entity;
    Prefs.generation = ctx->generation;
    if (!PromptOpen) return SettingsFrame(out, theme, content);

    Div frame, center, blocker, scrim;
    stack(&frame, true, 0);
    fullWidth(&frame);
    length(DivStyle(&frame), Style::Height, 1, 2);
    PushChild(frame.data + 0x40, content);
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
    confirmation(&modal, ctx);
    PushChild(scrim.data + 0x40, &modal);
    append(&frame, &scrim);
    IntoAny(&wrapped, &frame);
    return SettingsFrame(out, theme, &wrapped);
}

__declspec(noinline) static void removal(Div* parent, Context* ctx) {
    Div row, copy, result;
    stack(&row, false, 16);
    auto style = DivStyle(&row);
    style[Style::AlignItems] = Style::Center;
    wrap(&row);
    textRow(&copy, "Uninstall CordPlus", "Restore the original Discord and restart the app.");
    grow(&copy);
    append(&row, &copy);
    Button button;
    action(&button, ctx, uninstall, "cordplus-uninstall", "Uninstall CordPlus");
    AddButton(&result, &row, &button);
    append(parent, &result);
}
