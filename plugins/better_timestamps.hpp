extern "C" {
    extern Byte ClockSeconds;
    void* NativeClock(void*, Word, Word, const void*, Byte);
    void* NativeCalendar(void*, Word, Word, const void*);
    Word LocalDay(const void*, Word);
    void* FormatTimestamp(void*, Word, unsigned, Word, const void*);
}

namespace builtins {
    struct Plugin_better_timestamps : Defaults {
        static bool start() {
            ClockSeconds = 1;
            return true;
        }

        static void stop() { ClockSeconds = 0; }
    };
} // namespace builtins

// Keep the host's timestamp, locale, time zone and owned String. Only the
// message row's display strings change. Tooltips and inline <t:...> stay native.
extern "C" void* MessageClock(void* out, Word sent, Word now, const void* locale, Byte timeOnly) {
    if (!ClockSeconds || !timeOnly) return NativeClock(out, sent, now, locale, timeOnly);
    return FormatTimestamp(out, sent, 'T', now, locale);
}

extern "C" void* MessageCalendar(void* out, Word sent, Word now, const void* locale) {
    if (!ClockSeconds) return NativeCalendar(out, sent, now, locale);
    // Alternate headers include a date outside the current local day.
    unsigned format = LocalDay(locale, sent) == LocalDay(locale, now) ? 'T' : 'S';
    return FormatTimestamp(out, sent, format, now, locale);
}
