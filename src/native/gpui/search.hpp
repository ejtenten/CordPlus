#pragma once

#include "types.hpp"

// All string variants below are borrowed from a live GPUI field during
// this render. The query never leaves the settings view or reaches disk.
struct Query {
    const char* text;
    Word size;

    static char lower(char c) { return c >= 'A' && c <= 'Z' ? char(c + 32) : c; }

    bool matches(const char* label, Word count) const {
        if (!size) return true;
        if (size > count) return false;
        for (Word i = 0; i <= count - size; ++i) {
            Word j = 0;
            while (j < size && lower(text[j]) == lower(label[i + j]))
                ++j;
            if (j == size) return true;
        }
        return false;
    }
};

struct Entity {
    Word handle[4];
};

struct SearchState {
    Entity field;
    void* app;
    void* window;
};

struct alignas(8) SearchBox {
#ifdef CP_101989
    Byte first[0x68];
    SharedString placeholder, label;
    Byte rest[0x100 - 0x98];
#else
    Byte first[0x50];
    SharedString placeholder, label;
    Byte rest[0xf0 - 0x80];
#endif
};

extern "C" {
    extern SearchState Search;
    void NewField(Entity*, void*, void*);
    const Byte* ReadField(const Entity*, void*);
    void MakeSearch(SearchBox*, Entity*);
    void SearchId(SearchBox*, SearchBox*, const char*, Word);
    void AddSearch(Div*, Div*, SearchBox*);
    void ReleaseField(Entity*);
}

static Query fieldValue(SearchState& state) {
    const Byte* value = ReadField(&state.field, state.app) + 0x98;
    if (*value < 24) return {reinterpret_cast<const char*>(value + 1), *value};
    auto str = reinterpret_cast<const SharedString*>(value);
    return {str->text + (*value == 24 ? 0 : 16), str->size};
}

__declspec(noinline) static void addField(Div* parent, Context* ctx, void* window, SearchState& state, bool args) {
    if (!state.app || state.window != window || state.app != ctx->app) {
        if (state.app) ReleaseField(&state.field);
        NewField(&state.field, ctx->app, window);
        state.app = ctx->app;
        state.window = window;
    }
    SearchBox seed, box;
    MakeSearch(&seed, &state.field);
    auto id = args ? literal("cordplus-command-args") : literal("cordplus-plugin-search");
    SearchId(&box, &seed, id.text, id.size);
    box.placeholder = args ? literal("Command arguments (optional)") : literal("Search for a plugin...");
    box.label = args ? literal("Local command arguments") : literal("Search plugins");
    Div next;
    AddSearch(&next, parent, &box);
    *parent = next;
}

__declspec(noinline) static Query searchBox(Div* parent, Context* ctx, void* window) {
    addField(parent, ctx, window, Search, false);
    return fieldValue(Search);
}
