#pragma once

#include "actions.hpp"
#include "../runtime/preferences.hpp"

extern "C" void CheckPlugin(Capture*, Word, void*, void*);

static Rc* capture(Context* ctx, unsigned index) {
    auto box = static_cast<Rc*>(Allocate(8, sizeof(Rc)));
    *box = {1, 1, {index, ctx ? ctx->entity : 0, ctx ? ctx->generation : 0, {Prefs.prompt}}};
    return box;
}

struct Button {
    Byte body[0x2c0];
    Rc* capture;
    Word* methods;
    Byte rest[0x32c - 0x2d0];
    Byte variant, flags[3];
};

static_assert(sizeof(Button) == 0x330);
extern "C" void MakeButton(Button*, const char*, Word, SharedString*);
extern "C" void AddButton(Div*, Div*, Button*);

template <Word N, Word M>
static void action(Button* button, Context* ctx, Action index, const char (&id)[N], const char (&text)[M]) {
    auto label = literal(text);
    MakeButton(button, id, N - 1, &label);
    button->variant = index == cancelRemoval ? 1 : 2; // Mana secondary / danger
    button->capture = capture(ctx, index);
    button->methods = Prefs.methods;
}
