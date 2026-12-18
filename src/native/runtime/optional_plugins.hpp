#pragma once

#include "../gpui/widgets.hpp"
#include "manager.hpp"

// Keep the shared assembly entry points available for reduced catalogs.

#ifndef CP_IMAGE_ZOOM
extern "C" bool ImageWheel(const Byte*, float, float) {
    return false;
}
#endif
#ifndef CP_EDIT_HISTORY
extern "C" void HistoryAbsent() {}
extern "C" void CaptureEdit() {}
extern "C" void CaptureReplacement() {}
extern "C" void AppendHistory() {}
#endif
#ifndef CP_MESSAGE_LOGGER
// The fixture has no message hooks. These symbols keep the shared ASM linkable.
extern "C" void LoggerAbsent() {
}

extern "C" void RetainMessage() {
}

extern "C" void RefreshDeleted() {
}

extern "C" void MarkDeleted() {
}

extern "C" void MarkText() {
}

extern "C" void FilterMedia() {
}

extern "C" void FilterReactions() {
}

extern "C" void IsDeleted() {
}

extern "C" void LocalTrashTitle() {
}

extern "C" void AppendLogRemoval() {
}
#endif
#ifndef CP_PLATFORM
extern "C" void PresenceReady(const void*) {
}

static void* addIndicators(void* row, Word, Option) {
    return row;
}

static unsigned devices(Word, Option) {
    return 0;
}

static bool visiblePresence(Word) {
    return false;
}

static void addDeviceIcons(Div*, unsigned, float) {
}
#endif
