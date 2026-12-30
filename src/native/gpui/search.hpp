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

__declspec(noinline) static Query searchBox(Div* parent, Context* ctx, void* window) {
    if (!Search.app || Search.window != window || Search.app != ctx->app) {
        if (Search.app) ReleaseField(&Search.field);
        NewField(&Search.field, ctx->app, window);
        Search.app = ctx->app;
        Search.window = window;
    }
    SearchBox seed, box;
    MakeSearch(&seed, &Search.field);
    constexpr char id[] = "cordplus-plugin-search";
    SearchId(&box, &seed, id, sizeof(id) - 1);
    box.placeholder = literal("Search for a plugin...");
    box.label = literal("Search plugins");
    Div next;
    AddSearch(&next, parent, &box);
    *parent = next;
    const Byte* value = ReadField(&Search.field, ctx->app) + 0x98;
    if (*value < 24) return {reinterpret_cast<const char*>(value + 1), *value};
    auto str = reinterpret_cast<const SharedString*>(value);
    return {str->text + (*value == 24 ? 0 : 16), str->size};
}
