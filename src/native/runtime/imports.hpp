#pragma once

#include "../gpui/types.hpp"

extern "C" {
    extern unsigned (*Env)(const wchar_t*, wchar_t*, unsigned);
    extern void* (*Module)(const wchar_t*);
    extern void* (*Symbol)(void*, const char*);
    extern int (*Directory)(const wchar_t*, void*);
    extern unsigned (*Attributes)(const wchar_t*);
    void MakeSwitch(void*, const char*, Word, unsigned);
    void SetTitle(void*, void*, SharedString*);
    void SwitchDiv(Div*, void*);
    void* Allocate(Word align, Word size);
    void Notify(void*, unsigned, unsigned);
    extern int (*Launch)(const wchar_t*, wchar_t*, void*, void*, int, unsigned, void*, const wchar_t*, void*,
                         void*);
    extern int (*CloseObject)(void*);
    extern unsigned (*WaitProcess)(void*, unsigned);
    extern int (*Dialog)(void*, const wchar_t*, const wchar_t*, unsigned);
    extern Byte PromptOpen, ShowPlugins;
    void FooterLink(Any*, const char*, Word, SharedString*, const char*, Word);
}
