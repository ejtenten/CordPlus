#pragma once

#include "controls.hpp"
#include "../gpui/click.hpp"
#include "../gpui/widgets.hpp"

extern "C" {
    void MakeModal(Modal*, SharedString*);
    void ModalBody(Modal*, Modal*, Div*);
    void ModalFooter(Modal*, Modal*, Div*);
}

static void configureDialog(Modal& dialog) {
#ifdef CP_101989
    dialog.body[0x3d4] = dialog.body[0x3d9] = dialog.body[0x3e0] = 1;
    dialog.body[0x3e5] = 0;
#else
    dialog.body[0x3c4] = dialog.body[0x3c9] = dialog.body[0x3d0] = 1;
#ifdef CP_101652
    dialog.body[0x3d5] = 0;
#else
    dialog.body[0x3d4] = 0;
#endif
#endif
}

#ifdef CP_101989
// Phoenix no longer has the three-row confirmation constructor.
enum class RemovalStep { Restore, DeleteSettings, Restart };

__declspec(noinline) static void consequence(Div* body, RemovalStep step, SharedString name, SharedString detail) {
    Div row, copy;
    stack(&row, false, 16);
    fullWidth(&row);
    DivStyle(&row)[Style::AlignItems] = Style::Center;
    constexpr unsigned tint = 0x969daaff;
    switch (step) {
    case RemovalStep::Restore: icon(&row, "icons/Undo.svg", tint, 22); break;
    case RemovalStep::DeleteSettings: icon(&row, "icons/Trash.svg", tint, 22); break;
    case RemovalStep::Restart: icon(&row, "icons/Refresh.svg", tint, 22); break;
    }
    TextBlock(&copy, &name, &detail);
    grow(&copy);
    append(&row, &copy);
    append(body, &row);
}

__declspec(noinline) static void consequenceDivider(Div* body) {
    Div line, painted;
    stack(&line, false, 0);
    fullWidth(&line);
    length(DivStyle(&line), Style::Height, 1);
    Hsla fill;
    Color(&fill, 0x858ea359);
    Background(&painted, &line, &fill);
    append(body, &painted);
}

__declspec(noinline) static void confirmationButtons(Div* out, Context* ctx) {
    Button cancel, confirm;
    action(&cancel, ctx, cancelRemoval, "cordplus-cancel", "Cancel");
    action(&confirm, ctx, confirmRemoval, "cordplus-confirm", "Uninstall");
    Div row, withCancel;
    stack(&row, false, 8);
    fullWidth(&row);
    DivStyle(&row)[Style::JustifyContent] = Style::FlexEnd;
    AddButton(&withCancel, &row, &cancel);
    AddButton(out, &withCancel, &confirm);
}
#else
extern "C" {
    void ConfirmRow(Any*, unsigned, SharedString*, SharedString*, Byte, void*);
    void ConfirmModal(Modal*, SharedString*, Any*, Button*, Button*);
}

template <Word N, Word M>
static void consequence(Any* row, void* app, unsigned glyph, const char (&name)[N], const char (&body)[M],
                        bool last = false) {
    auto title = literal(name);
    auto detail = literal(body);
#ifdef CP_101652
    // Seven entries precede all three confirmation icons in this profile.
    glyph += 7;
#endif
    ConfirmRow(row, glyph, &title, &detail, last, app);
}

#endif
__declspec(noinline) static void confirmation(Any* out, Context* ctx) {
#ifdef CP_101989
    Div body;
    stack(&body, true, 16);
    // Mana already supplies the 24 px horizontal insets for both slots.
    fullWidth(&body);
    length(DivStyle(&body), Style::PaddingBottom, 8);
    consequence(&body, RemovalStep::Restore, literal("Restore Discord"),
                literal("CordPlus and its plugins will be removed."));
    consequenceDivider(&body);
    consequence(&body, RemovalStep::DeleteSettings, literal("Delete plugin settings"),
                literal("Your Discord account and messages will stay intact."));
    consequenceDivider(&body);
    consequence(&body, RemovalStep::Restart, literal("Restart Discord"),
                literal("Save your work before continuing."));
#else
    Any rows[3];
    consequence(&rows[0], ctx->app, 0x286, "Restore Discord", "CordPlus and its plugins will be removed.");
    consequence(&rows[1], ctx->app, 0x27f, "Delete plugin settings",
                "Your Discord account and messages will stay intact.");
    consequence(&rows[2], ctx->app, 0x20e, "Restart Discord", "Save your work before continuing.", true);
#endif
#ifndef CP_101989
    Button cancel, confirm;
    action(&cancel, ctx, cancelRemoval, "cordplus-cancel", "Cancel");
    action(&confirm, ctx, confirmRemoval, "cordplus-confirm", "Uninstall");
#endif
    auto title = literal("Uninstall CordPlus?");
    Modal dialog;
#ifdef CP_101989
    Modal withBody;
    MakeModal(&dialog, &title);
    length(dialog.body, 0x90, 444, 1);
    configureDialog(dialog);
    dialog.body[0x3d4] = 0; // Show the native header as well as the accessible title.
    ModalBody(&withBody, &dialog, &body);
    Div footer;
    confirmationButtons(&footer, ctx);
    ModalFooter(&dialog, &withBody, &footer);
#else
    ConfirmModal(&dialog, &title, rows, &cancel, &confirm);
#endif
    ModalAny(out, &dialog, &SettingsLocation);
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
