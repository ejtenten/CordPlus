#pragma once

#include "manager.hpp"
#include "../gpui/types.hpp"

// Phoenix passes a borrowed client to the typing notifier. In the reply
// path it obtains the same client from the chat pane's view context.
struct ClientRead {
    const Byte* lock;
    Word metadata[3];
};

struct ComposerChannel {
    Byte prefix[0xbc];
    unsigned short type;
};

extern "C" {
    void* ChatWorkspace(void* context);
    void* WorkspaceClient(void* workspace);
    void ReadClient(ClientRead*, void* client, const void* location);
    void EndRead(ClientRead*);
    const ComposerChannel* FindChannel(const void* channels, const Word* id);
    Byte Relationship(const void* state, Word user);
    extern const Byte ComposerLocation;
}

extern "C" bool HideTyping(void* client, Word channel) {
    bool direct = selected(Option::direct), groups = selected(Option::groups);
    bool servers = selected(Option::servers);
    if (direct == groups && groups == servers) return direct;

    ClientRead read;
    ReadClient(&read, client, &ComposerLocation);
#ifdef CP_101989
    auto info = FindChannel(read.lock + 0x3b00, &channel);
#elif defined(CP_101652)
    auto info = FindChannel(read.lock + 0x36a0, &channel);
#else
    auto info = FindChannel(read.lock + 0x3c60, &channel);
#endif
    // Like Phoenix's composer, treat types 1, 3 and 18 as private channels.
    // Without a cached channel leave the native notifier alone.
    bool hide = false;
    if (info) {
        unsigned kind = info->type;
        hide = kind == 3 ? groups : (kind == 1 || kind == 18) ? direct : servers;
    }
    EndRead(&read);
    return hide;
}

extern "C" bool QuietReply(void* context, Word author) {
    bool friends = selected(Option::friends), others = selected(Option::strangers);
    if (friends == others) return friends;

    ClientRead read;
    ReadClient(&read, WorkspaceClient(ChatWorkspace(context)), &ComposerLocation);
    bool isFriend = Relationship(read.lock + 0x10, author) == 1;
    EndRead(&read);
    return isFriend ? friends : others;
}
