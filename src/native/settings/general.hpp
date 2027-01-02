#pragma once

#include "../badges/widgets.hpp"

template <Word N, Word M, Word K>
__declspec(noinline) static void preference(Div* parent, Context* ctx, Action index, bool enabled,
                                            bool disabled, const char (&id)[K], const char (&title)[N],
                                            const char (&description)[M]) {
    Switch seed, option;
    MakeSwitch(&seed, id, K - 1, enabled);
    auto name = literal(title);
    SetTitle(&option, &seed, &name);
    option.detail = literal(description);
    option.flags[1] = disabled;
    option.capture = nullptr;
    option.methods = nullptr;
    if (!disabled) {
        option.capture = capture(ctx, index);
        option.capture->value.change = {!enabled, false};
        option.methods = Prefs.methods;
    }
    Div control;
    SwitchDiv(&control, &option);
    fullWidth(&control);
    append(parent, &control);
}

template <Word N>
__declspec(noinline) static void versionButton(Div* parent, const char (&text)[N], bool active) {
    Div base, labeled, painted, button;
    stack(&base, false, 0);
    auto style = DivStyle(&base);
    style[Style::AlignItems] = style[Style::JustifyContent] = Style::Center;
    if (active) style[Style::Cursor] = Style::Pointer;
    roundCorners(style, 8);
    for (unsigned i = 0; i < 4; ++i)
        length(style, Style::PaddingTop + 8 * i, i % 2 ? 16.0f : 8.0f);
    auto title = literal(text);
    Label label;
    MakeLabel(&label, 0x12, &title, &SettingsLocation);
    label.tone = active ? 1 : 2;
    AddLabel(&labeled, &base, &label);
    Hsla color;
    Color(&color, active ? 0xe94e38ff : 0x858ea335);
    Background(&painted, &labeled, &color);
    if (!active) {
        append(parent, &painted);
        return;
    }
    constexpr char key[] = "cordplus-download";
    Div target;
    DivId(&target, &painted, key, sizeof(key) - 1);
    hoverBackground(&button, &target, 0xff765eff);
    badgeClick(&button, download);
    append(parent, &button);
}

__declspec(noinline) static void badgeSettings(Div* parent, Context* ctx) {
    sectionText(parent, "General");
    preference(parent, ctx, showSelf, Badges.share, false, "cordplus-share", "Show my badge",
               "While visible on Discord, share a temporary hash of your Discord ID with cord.plus. "
               "Turning this off also hides other people's badges.");
    preference(parent, ctx, showOthers, Badges.share && Badges.show, !Badges.share, "cordplus-show",
               "Show CordPlus badges",
               "See badges in profiles, member lists, chats and DMs. "
               "CordPlus is open source, so badges don't prove usage.");
    if (Badges.failed) {
        Div warning;
        textRow(&warning, "Change not saved",
                "Check write access to CordPlus settings before restarting Discord.");
        append(parent, &warning);
    }
    sectionText(parent, "Client");
    Div row, copy;
    stack(&row, false, 16);
    DivStyle(&row)[Style::AlignItems] = Style::Center;
    wrap(&row);
    auto version = Badges.view ? static_cast<UpdateState>(Badges.view->version) : UpdateState::Unavailable;
    if (Badges.view) Badges.view->refresh = 1;
    if (version == UpdateState::CompatibilityUnknown)
        textRow(&copy, "Update CordPlus", "New version available. The installer will check Discord compatibility.");
    else if (version == UpdateState::Available)
        textRow(&copy, "Update CordPlus", "A new version is available. Open the download page.");
    else if (version == UpdateState::Current)
        textRow(&copy, "Update CordPlus", "You're using the latest version of CordPlus.");
    else if (version == UpdateState::Checking)
        textRow(&copy, "Update CordPlus", "Checking for a newer version...");
    else
        textRow(&copy, "Update CordPlus", "Couldn't check for updates. Check your connection.");
    grow(&copy);
    append(&row, &copy);
    if (canOpenDownload(version))
        versionButton(&row, "Update", true);
    else if (version == UpdateState::Current)
        versionButton(&row, "Up to date", false);
    else if (version == UpdateState::Checking)
        versionButton(&row, "Checking...", false);
    else
        versionButton(&row, "Unavailable", false);
    append(parent, &row);
}
