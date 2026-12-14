#pragma once

// Windows x64, Phoenix 2.0.101321. All widgets are owned by the GPUI tree.
// The build resolves these named functions only for the pinned client.
using Word = unsigned long long;
using Byte = unsigned char;

struct alignas(8) Div {
    Byte data[0x88];
};

struct SharedString {
    Word storage;
    const char* text;
    Word size;
};

struct Context {
    void* app;
    unsigned entity;
    unsigned generation;
};

struct Any {
    Word data[4];
};

extern "C" {
    extern const Byte SettingsLocation;
    void DivNew(Div*, const void*);
    void Flex(Div*, Div*);
    void Column(Div*, Div*);
    void TextBlock(Div*, SharedString*, SharedString*);
    void AddDiv(Div*, Div*, Div*);
    void IntoAny(Any*, Div*);
}

template <Word N> static SharedString literal(const char (&value)[N]) {
    return {24, value, N - 1}; // SharedString::Static, no allocation or release
}

template <Word N, Word M> static void textRow(Div* out, const char (&title)[N], const char (&detail)[M]) {
    auto label = literal(title);
    auto body = literal(detail);
    TextBlock(out, &label, &body);
}
