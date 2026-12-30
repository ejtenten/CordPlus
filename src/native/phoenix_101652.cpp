// Phoenix 2.0.101652 retains the native CordPlus settings tree. Only
// the GPUI operations inlined by this build need profile-specific adapters.
#define CP_101652
#include "plugins.cpp"

#ifdef CP_101989
static_assert(sizeof(Label) == 0x328 && sizeof(Modal) == 0x3f0);
#else
static_assert(sizeof(Label) == 0x328 && sizeof(Modal) == 0x3e0);
#endif

struct ClickList {
    Word capacity;
    struct Entry {
        Rc* capture;
        Word* methods;
    }* entries;
    Word count;
};

extern "C" {
    void GrowClicks(ClickList*);
    void AllocStart();
    void* AllocBytes(Word size, Word align);
    __declspec(noreturn) void AllocFailure(Word align, Word size);
    void TitleBody(void* out, void* source, SharedString* title);
}

extern "C" void* Allocate(Word align, Word size) {
    AllocStart();
    if (void* data = AllocBytes(size, align)) return data;
    AllocFailure(align, size);
}

extern "C" void PushClick(void* slot, Rc* item, Word* methods) {
    auto list = static_cast<ClickList*>(slot);
    if (list->count == list->capacity) GrowClicks(list);
    list->entries[list->count++] = {item, methods};
}

// TitleBody consumes the prefix of the switch. Move the
// complete control to the caller, preserving the caption and state bits.
extern "C" void SetTitle(void* out, void* seed, SharedString* title) {
    auto dest = static_cast<Switch*>(out);
    auto source = static_cast<Switch*>(seed);
    *dest = *source;
    TitleBody(dest, source, title);
}

// The renderer now inlines the grayscale setter. Detach both shared
// objects before changing the style and return the new owning pointer.
extern "C" {
    Byte* WritableRow(void**);
    void* NewRowStyle();
    Byte* WritableStyle(void**);
}

extern "C" void* Grayscale(void* row) {
    auto style = reinterpret_cast<void**>(WritableRow(&row) + 0xa8);
    if (!*style) *style = NewRowStyle();
    WritableStyle(style)[0x2b3] = 1;
    return row;
}

extern "C" Div* ProfileName(Div* out, Div* row, Any* name, Word id) {
#ifdef CP_101989
    // profile-name is a column in this layout. Keep the name and devices
    // in one horizontal child, leaving the other profile fields alone.
    unsigned states = devices(id, Option::profiles);
    Div actions;
    bool extra = actionRow(&actions,id,4);
    if (states || extra) {
        Div seed, line;
        stack(&seed, false, 0);
        DivStyle(&seed)[Style::AlignItems] = Style::Center;
        AddName(&line, &seed, name);
        if (states) addDeviceIcons(&line, states, 20);
        if (extra) append(&line,&actions);
        IntoAny(name, &line);
    }
    AddName(out, row, name);
#else
    AddName(out, row, name);
    addDeviceIcons(out, devices(id, Option::profiles), 20);
    appendActions(out,id,4);
#endif
    return out;
}
