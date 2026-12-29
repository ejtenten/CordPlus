#pragma once

#include "link_filter.hpp"

extern "C" long _InterlockedExchange(long volatile*, long);
#pragma intrinsic(_InterlockedExchange)

namespace community {
    struct Channel {
        volatile CommunityView& state;
        void* request;
        void* response;
        int (*signal)(void*);
        Word deadline;

        void put(Word index, char c) {
            if (state.sequence == state.reply) state.query[index] = c;
        }

        Word remove(unsigned size) {
            Word now = Badges.tick();
            if (now >= deadline || state.sequence != state.reply) return 0;
            state.size = size;
            unsigned n = state.sequence + 1;
            state.sequence = n;
            if (!signal(request)) return 0;
            while (WaitProcess(response, unsigned(deadline - now)) == 0) {
                if (state.reply == n) return state.mask;
                now = Badges.tick();
                if (now >= deadline) break;
            }
            return 0;
        }
    };

    static Word clean(volatile CommunityView& state, char* text, Word length) {
        if (state.sequence != state.reply) return length;
        auto kernel = Module(L"kernel32.dll");
        auto open = api<void* (*)(unsigned, int, const wchar_t*)>(kernel, "OpenEventW");
        auto signal = api<int (*)(void*)>(kernel, "SetEvent");
        auto pid = api<unsigned (*)()>(kernel, "GetCurrentProcessId");
        if (!open || !signal || !pid) return length;
        wchar_t request[48] = L"Local\\CordPlus.Links.";
        wchar_t response[48] = L"Local\\CordPlus.Reply.";
        appendPid(request, pid());
        appendPid(response, pid());
        Channel channel{state, open(2, 0, request), open(0x100000, 0, response), signal, Badges.tick() + 80};
        if (channel.request && channel.response) length = filter(text, length, channel);
        if (channel.request) CloseObject(channel.request);
        if (channel.response) CloseObject(channel.response);
        return length;
    }
}

// CreateOutgoing copies the borrowed draft into an owned Rust String. Its
// capacity, pointer, length stores are covered by the Phoenix reference maps.
struct OutgoingMessage {
    Byte before[0xe0];
    Word capacity;
    char* text;
    Word length;
};
extern "C" OutgoingMessage* CreateOutgoing(OutgoingMessage*, const char*, Word, Word);
extern "C" OutgoingMessage* Outgoing(OutgoingMessage* output, const char* draft, Word size, Word nonce) {
    auto message = CreateOutgoing(output, draft, size, nonce);
    auto view = Badges.view;
    if (view && view->community.active && view->community.ready == 1 && Badges.tick && message == output &&
        size >= 10 && size <= 32768 &&
        output->length == size && output->capacity >= size && output->text && output->text != draft) {
        Word q = 0;
        while (q < size && draft[q] != '?') ++q;
        if (q < size && !_InterlockedExchange(&Badges.sending, 1)) {
            output->length = community::clean(view->community, output->text, size);
            _InterlockedExchange(&Badges.sending, 0);
        }
    }
    return message;
}
