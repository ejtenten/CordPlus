#pragma once

#include "../runtime/helpers.hpp"
#include "../runtime/optional_plugins.hpp"
#include "../background/scene.hpp"
#include "../runtime/actions.hpp"
#include "../runtime/local_commands.hpp"

#include "version.h"

// The layout is shared with src/badges/BadgeView.cs. Only this process writes the owner
// and preferences. The signed local helper writes the version and matches.
struct BadgeEntry {
    Word prefix, suffix, until;
};

// Immutable strings once a slot goes live. GPUI borrows them past the render.
// Removed slots are retired for the rest of the session.
struct CommunityCard {
    unsigned flags;
    char name[64], description[192], id[28], tile[28], gear[28], star[28];
    char info[12];
};
struct CommunityView {
    unsigned active, command, handled, sequence, reply, size, error, ready;
    Word mask;
    char query[4096];
    CommunityCard cards[256];
};
static_assert(sizeof(CommunityCard) == 384 && sizeof(CommunityView) == 4136 + 256 * 384);

struct LibraryCard {
    unsigned status;
    char name[64], description[192], author[152], button[28];
};
struct LibraryView {
    unsigned request, state;
    LibraryCard cards[2048];
};
static_assert(sizeof(LibraryCard) == 440 && sizeof(LibraryView) == 8 + 2048 * 440);

// Phoenix owns publication. The helper chooses which optional observations to request.
struct PluginObservation {
    Word revision, id, channel, edited;
    unsigned length, reserved;
    char text[4096];
};
struct PluginFeed {
    unsigned flags, sequence;
    Word profile, profileTick, enabled, available;
    PluginObservation messages[64];
};
static_assert(sizeof(PluginFeed) == 40 + 64 * 4136);

struct BadgeView {
    Word owner, revision, read;
    Word serial, accepted, slot, count;
    Word version, refresh;
    unsigned editor, background;
    BadgeEntry entries[4096];
    PreviewMetrics preview;
    CommunityView community;
    LibraryView library;
    PluginFeed feed;
    ActionBridge bridge;
    LocalCommands commands;
    unsigned accountFeed, accountSignals;
    Word accountGeneration;
};

static_assert(sizeof(BadgeView) == 80 + 24 * 4096 + 56 + sizeof(CommunityView) + sizeof(LibraryView) +
              sizeof(PluginFeed) + sizeof(ActionBridge) + sizeof(LocalCommands) + 16);
// Version states are written by UpdateMonitor.cs. Both newer states open the same fixed page.
enum class UpdateState : Word { Checking, Current, Available, Unavailable, CompatibilityUnknown };
static bool canOpenDownload(UpdateState state) {
    return state == UpdateState::Available || state == UpdateState::CompatibilityUnknown;
}
using Tick = Word (*)();
using Hash = int (*)(void*, void*, unsigned, void*, unsigned, void*, unsigned);

struct BadgeState {
    volatile BadgeView* view;
    Word owner;
    Tick tick;
    Hash hash;
    void* sha;
    void* worker;
    bool share, show, seen, failed;
    Word methods[6];
    Word listener[4];
    Word handler;
    Word lastTry;
    long sending;
    Word pluginMethods[6];
    struct MenuChoice {
        Word id;
        unsigned token, serial;
    } choices[32];
    unsigned menuSerial;
};

static_assert(sizeof(BadgeState) <= 4096 - 3120);
extern "C" BadgeState Badges;

static void publishBuiltins() {
    if (!Badges.view) return;
    Word enabled = 0, available = 0;
#if CP_COUNT
    for (unsigned i = 0; i < CP_COUNT; ++i) {
        if (unavailable(i)) continue;
        available |= Word(1) << i;
        if (Plugins.enabled[i]) enabled |= Word(1) << i;
    }
#endif
    Badges.view->feed.enabled = enabled;
    Badges.view->feed.available = available;
}

template <class T> static T api(void* module, const char* name) {
    return reinterpret_cast<T>(Symbol(module, name));
}

static void syncVisibility() {
    auto v = Badges.view;
    if (!v) return;
    Word id = Badges.share ? Badges.owner : 0;
    Word read = id && Badges.show;
    if (v->owner == id && v->read == read) return;
    v->revision = v->revision + 1;
    v->owner = id;
    v->read = read;
    v->revision = v->revision + 1;
}

static void appendPid(wchar_t* out, unsigned pid) {
    while (*out)
        ++out;
    wchar_t digits[10];
    unsigned count = 0;
    do {
        digits[count++] = wchar_t(L'0' + pid % 10);
        pid /= 10;
    } while (pid);
    while (count)
        *out++ = digits[--count];
    *out = 0;
}

static void* sharedView(void* kernel, unsigned pid, wchar_t* name, unsigned size) {
    using Create = void* (*)(void*, void*, unsigned, unsigned, unsigned, const wchar_t*);
    using Map = void* (*)(void*, unsigned, unsigned, unsigned, Word);
    auto create = api<Create>(kernel, "CreateFileMappingW");
    auto map = api<Map>(kernel, "MapViewOfFile");
    auto error = api<unsigned (*)()>(kernel, "GetLastError");
    if (!create || !map || !error) return nullptr;
    appendPid(name, pid);
    auto file = create(reinterpret_cast<void*>(~Word(0)), nullptr, 4, 0, size, name);
    if (!file) return nullptr;
    // Do not attach to an existing mapping belonging to another process.
    auto view = error() == 183 ? nullptr : map(file, 6, 0, 0, size);
    // Keep the mapping handle open so the local worker can open it by name.
    if (!view) CloseObject(file);
    return view;
}

static bool connectView(void* kernel, unsigned pid) {
    Badges.tick = api<Tick>(kernel, "GetTickCount64");
    if (!Badges.tick) return false;
    wchar_t name[48] = L"Local\\CordPlus.Badges.";
    Badges.view = static_cast<BadgeView*>(sharedView(kernel, pid, name, sizeof(BadgeView)));
    if (!Badges.view) return false;
    publishBuiltins();
#ifdef CP_101989
    // -1 means Phoenix cannot provide the link API on this build.
    if (UnavailablePlugin & 0x80) Badges.view->community.ready = ~0u;
#endif
    using Load = void* (*)(const wchar_t*, void*, unsigned);
    auto load = api<Load>(kernel, "LoadLibraryExW");
    auto bcrypt = load ? load(L"bcrypt.dll", nullptr, 0x800) : nullptr; // system32 only
    if (bcrypt) {
        using Open = int (*)(void**, const wchar_t*, const wchar_t*, unsigned);
        auto open = api<Open>(bcrypt, "BCryptOpenAlgorithmProvider");
        if (open && open(&Badges.sha, L"SHA256", nullptr, 0) == 0)
            Badges.hash = api<Hash>(bcrypt, "BCryptHash");
    }
    return true;
}

__declspec(noinline) static bool startWorker() {
    auto kernel = Module(L"kernel32.dll");
    auto getPid = api<unsigned (*)()>(kernel, "GetCurrentProcessId");
    if (!getPid) return false;
    unsigned pid = getPid();
    if (!Badges.view && !connectView(kernel, pid)) return false;
    syncVisibility();
    wchar_t args[80] = L"Update-" CP_TEXT(CP_VERSION) L".exe --client ";
    appendPid(args, pid);
    Badges.lastTry = Badges.tick();
    Badges.worker = startHelper(L"\\CordPlus\\Update-" CP_TEXT(CP_VERSION) L".exe", args);
    if (!Badges.worker) Badges.view->version = static_cast<Word>(UpdateState::Unavailable);
    return Badges.worker != nullptr;
}

// Phoenix's account panel supplies Option<UserId> and the raw display
// status. The native fallback for an unknown status is deliberately skipped.
struct PanelAccount {
    Word hasId, id;
#ifdef CP_101989
    // The byte immediately before the status now holds an independent flag.
    Byte rest[0x181 - 16], status;
#elif defined(CP_101652)
    Byte rest[0x180 - 16], status;
#else
    Byte rest[0x148 - 16], status;
#endif
};

extern "C" void AccountReady(const PanelAccount* user) {
    Word previous = Plugins.account;
    bool first = !Badges.seen;
    Badges.seen = true;
    // The local indicator filter also applies while invisible or not sharing a badge.
    Plugins.account = user->hasId == 1 && user->id >= (Word(1) << 40) && !(user->id >> 63) ? user->id : 0;
    if (previous != Plugins.account && Badges.view) {
        auto view = Badges.view;
        view->accountGeneration = view->accountGeneration + 1;
        view->accountFeed = view->feed.sequence;
        view->accountSignals = view->bridge.sequence;
        view->feed.profile = view->feed.profileTick = 0;
        for (auto& choice : Badges.choices) choice.token = 0;
        view->accountGeneration = view->accountGeneration + 1;
    }
    Plugins.desktopStatus = user->status <= 2 ? user->status + 1 : 0;
    Badges.owner = user->status <= 2 ? Plugins.account : 0;
    if (!Plugins.started) {
        BootPlugins();
        return;
    }
#ifdef CP_101652
    if (first && !Badges.worker) {
#else
    if (first) {
#endif
        startWorker();
        return;
    }
    syncVisibility();
    if (Badges.tick && Badges.tick() - Badges.lastTry >= 30000) {
        Badges.lastTry = Badges.tick();
        if (Badges.worker && WaitProcess(Badges.worker, 0) == 258) return;
        if (Badges.worker) CloseObject(Badges.worker);
        startWorker();
    }
}

static bool matchesBadge(volatile BadgeView* v, Word id, Word slot, Word count, Word now) {
    Word input[3] = {0x73756c5064726f43ULL, id, slot}; // "CordPlus", LE64(id), LE64(slot)
    Word digest[4];
    if (Badges.hash(Badges.sha, nullptr, 0, input, sizeof(input), digest, sizeof(digest))) return false;
    Word low = 0, high = count;
    while (low < high) {
        Word mid = (low + high) / 2;
        if (v->entries[mid].prefix < digest[0])
            low = mid + 1;
        else
            high = mid;
    }
    while (low < count && v->entries[low].prefix == digest[0]) {
        if (v->entries[low].suffix == digest[1] && now < v->entries[low].until) return true;
        ++low;
    }
    return false;
}

static bool showBadge(Word id) {
    auto v = Badges.view;
    if (!v || !Badges.share || !Badges.show || !Badges.owner || !Badges.hash || id == Badges.owner ||
        !visiblePresence(id))
        return false;
    Word serial = v->serial;
    Word count = v->count;
    Word slot = v->slot;
    if ((serial & 1) || !serial || !count || count > 4096 || !slot || v->accepted != v->revision ||
        v->owner != Badges.owner || !v->read)
        return false;
    Word now = Badges.tick();
    bool match = matchesBadge(v, id, slot, count, now) || matchesBadge(v, id, slot - 1, count, now);
    return match && v->serial == serial && v->accepted == v->revision;
}
