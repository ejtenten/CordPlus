#pragma once

// PromptOpen is also cleared by the native settings navigation.
enum class Panel : unsigned char { None, Removal, Devices, Typing, Replies, Images, Community, Failure };

// Keep names independent of catalog order. Inline strings need no absolute
// pointers in the read-only section of the native object.
#define CP_OPTIONS(X)                                                                                        \
    X(Devices, dmList, "DM list")                                                                            \
    X(Devices, profiles, "User profiles")                                                                    \
    X(Devices, members, "Server and group member lists")                                                     \
    X(Devices, chat, "Chat")                                                                                 \
    X(Devices, self, "Show my own indicator")                                                                \
    X(Typing, direct, "Direct messages")                                                                     \
    X(Typing, groups, "Group chats")                                                                         \
    X(Typing, servers, "Servers")                                                                            \
    X(Replies, friends, "Friends")                                                                           \
    X(Replies, strangers, "Non-friends")

enum class Option : unsigned {
#define CP_ENUM(panel, key, title) key,
    CP_OPTIONS(CP_ENUM)
#undef CP_ENUM
    count
};

struct OptionSpec {
    Panel panel;
    unsigned char idSize, titleSize;
    wchar_t key[24];
    char id[32], title[36];
};

constexpr OptionSpec options[] = {
#define CP_SPEC(panel, key, title)                                                                           \
    {Panel::panel, sizeof("cordplus-option-" #key) - 1, sizeof(title) - 1, CP_TEXT(#panel "." #key),         \
     "cordplus-option-" #key, title},
    CP_OPTIONS(CP_SPEC)
#undef CP_SPEC
};
#undef CP_OPTIONS

constexpr unsigned optionCount = unsigned(Option::count);
