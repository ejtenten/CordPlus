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
#ifdef CP_101989
    Byte body[0x2e8];
    Rc* capture;
    Word* methods;
    Byte rest[0x357 - 0x2f8];
    Byte variant, flags[8];
#else
    Byte body[0x2c0];
    Rc* capture;
    Word* methods;
    Byte rest[0x32c - 0x2d0];
    Byte variant, flags[3];
#endif
};

#ifdef CP_101989
static_assert(sizeof(Button) == 0x360);
#else
static_assert(sizeof(Button) == 0x330);
#endif

struct alignas(8) Modal {
#ifdef CP_101989
    Byte body[0x3f0];
#elif defined(CP_101652)
    Byte body[0x3e0];
#else
    Byte body[0x3d8];
#endif
};

extern "C" void ModalAny(Any*, Modal*, const void*);
extern "C" void MakeButton(Button*, const char*, Word, SharedString*);
extern "C" void AddButton(Div*, Div*, Button*);

template <Word N, Word M>
static void action(Button* button, Context* ctx, Action index, const char (&id)[N], const char (&text)[M]) {
    auto label = literal(text);
    MakeButton(button, id, N - 1, &label);
    // Mana primary, secondary and danger buttons.
    button->variant = index == dismissOptions ? 0 : index == cancelRemoval ? 1 : 2;
    button->capture = capture(ctx, index);
    button->methods = Prefs.methods;
}
