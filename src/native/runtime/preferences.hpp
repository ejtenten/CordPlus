#pragma once

#include "imports.hpp"
#include "../gpui/search.hpp"

// Storage uses one INI file in LocalAppData. Keys come from the compiled
// catalog only. New keys added by editing the INI never register code.
using ReadIni = unsigned (*)(const wchar_t*, const wchar_t*, unsigned, const wchar_t*);
using WriteIni = int (*)(const wchar_t*, const wchar_t*, const wchar_t*, const wchar_t*);

struct Preferences {
    wchar_t file[320];
    ReadIni read;
    WriteIni write;
    Word methods[6];
    unsigned frame, generation, prompt;
    bool optionFailed;
    bool libraryRequested;
    void* removing;
    unsigned libraryLimit;
    Word libraryFilter;
    unsigned failure;
    SearchState arguments;
    Word commandAccount, commandFilter;
    unsigned commandRevision, selectedCommand, commandPage, commandEpoch;
};

static_assert(sizeof(Preferences) <= 3008 - 2048);
extern "C" Preferences Prefs;

static bool preparePreferences() {
    if (Prefs.read && Prefs.write) return true;
    unsigned n = Env(L"LOCALAPPDATA", Prefs.file, 280);
    if (!n || n >= 280) return false;
    for (auto c : L"\\CordPlus")
        Prefs.file[n++] = c;
    Directory(Prefs.file, nullptr);
    unsigned attributes = Attributes(Prefs.file);
    if ((attributes & 0x410) != 0x10) return false;
    --n;
    for (auto c : L"\\settings.ini")
        Prefs.file[n++] = c;
    attributes = Attributes(Prefs.file);
    if (attributes != 0xffffffff && (attributes & 0x410)) return false;
    auto k = Module(L"kernel32.dll");
    Prefs.read = reinterpret_cast<ReadIni>(Symbol(k, "GetPrivateProfileIntW"));
    Prefs.write = reinterpret_cast<WriteIni>(Symbol(k, "WritePrivateProfileStringW"));
    return Prefs.read && Prefs.write;
}

bool readChoice(const wchar_t* section, const wchar_t* id, bool fallback) {
    return preparePreferences() ? Prefs.read(section, id, fallback, Prefs.file) == 1 : fallback;
}

bool writeChoice(const wchar_t* section, const wchar_t* id, bool enabled) {
    return preparePreferences() && Prefs.write(section, id, enabled ? L"1" : L"0", Prefs.file);
}
