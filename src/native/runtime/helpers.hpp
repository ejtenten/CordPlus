#pragma once

#include "preferences.hpp"

static bool removalRunning() {
    if (!Prefs.removing) return false;
    if (WaitProcess(Prefs.removing, 0) == 258) return true; // WAIT_TIMEOUT
    CloseObject(Prefs.removing);
    Prefs.removing = nullptr;
    return false;
}

template <Word N> static void* startHelper(const wchar_t (&suffix)[N], wchar_t* args) {
    wchar_t file[280 + N];
    unsigned n = Env(L"LOCALAPPDATA", file, 280);
    if (n && n < 280) {
        for (auto c : suffix)
            file[n++] = c;
        if (Attributes(file) & 0x410) return nullptr; // missing, directory or link

        struct Startup {
            unsigned size;
            Byte fields[100];
        } startup = {104, {}};

        struct Process {
            void* process;
            void* thread;
            unsigned pid, tid;
        } info;

        // CreateProcessW requires a writable command line. The explicit image
        // path fixes the executable, even when LOCALAPPDATA contains spaces.
        if (Launch(file, args, nullptr, nullptr, 0, 0, nullptr, nullptr, &startup, &info)) {
            CloseObject(info.thread);
            return info.process;
        }
    }
    return nullptr;
}
