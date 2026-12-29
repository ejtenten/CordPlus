#pragma once

// Operate only on a fresh UTF-8 copy. The callback sees an ASCII DNS name and
// query names. Its only possible result is a subset of the original fields.
namespace community {
    inline char lower(char c) { return c >= 'A' && c <= 'Z' ? char(c + 32) : c; }
    inline bool nameChar(char c) {
        return (lower(c) >= 'a' && lower(c) <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '.';
    }
    inline bool boundary(char c) {
        return Byte(c) <= 32 || c == '<' || c == '>' || c == '"' || c == 96 || c == '|';
    }
    inline bool trailing(char c) {
        return c == '.' || c == ',' || c == ';' || c == '!' || c == ':' || c == ')' || c == ']' || c == '}';
    }

    template<class Handler>
    Word filter(char* text, Word length, Handler& handler) {
        Word written = 0, i = 0;
        unsigned ticks = 0;
        while (i < length) {
            char c = text[i];
            if (c == 96) {
                unsigned n = 1;
                while (i + n < length && text[i+n] == 96) ++n;
                if (!ticks || ticks == n) ticks = ticks ? 0 : n;
                while (n--) text[written++] = text[i++];
                continue;
            }
            if (ticks || i + 8 >= length || lower(c) != 'h' ||
                (i && (nameChar(text[i-1]) || text[i-1] == '/' || text[i-1] == '=')) ||
                lower(text[i+1]) != 't' || lower(text[i+2]) != 't' || lower(text[i+3]) != 'p') {
                text[written++] = text[i++];
                continue;
            }
            Word start = i + (lower(text[i+4]) == 's' ? 5 : 4);
            if (text[start] != ':' || text[start+1] != '/' || text[start+2] != '/') {
                text[written++] = text[i++];
                continue;
            }
            start += 3;
            Word end = start;
            while (end < length && !boundary(text[end])) ++end;
            while (end > start && trailing(text[end-1])) --end;
            Word host = start;
            while (host < end && nameChar(text[host])) ++host;
            Word q = host;
            if (host > start && host - start <= 253 && host < end && (text[host] == '/' || text[host] == '?')) {
                while (q < end && text[q] != '?' && text[q] != '#') ++q;
            }
            Word last = q;
            while (last < end && text[last] != '#') ++last;
            Word mask = 0;
            if (q < last && text[q] == '?' && last > q+1 && last-q <= 3800) {
                Word size = 0;
                for (Word j = start; j < host; ++j) handler.put(size++, lower(text[j]));
                unsigned fields = 0;
                bool valid = true;
                for (Word j = q; j < last && valid;) {
                    ++j;
                    if (++fields > 64 || j == last || text[j] == '=' || text[j] == '&') break;
                    handler.put(size++, '\n');
                    while (j < last && text[j] != '=' && text[j] != '&') {
                        char k = text[j++];
                        if (!nameChar(k) && k != '_' && k != '~') valid = false;
                        handler.put(size++, lower(k));
                    }
                    while (j < last && text[j] != '&') ++j;
                    if (valid && j == last) mask = handler.remove(unsigned(size));
                }
            }
            if (mask) {
                while (i < q) text[written++] = text[i++];
                bool first = true;
                while (i < last) {
                    ++i;
                    if (!(mask & 1)) {
                        text[written++] = first ? '?' : '&';
                        first = false;
                        while (i < last && text[i] != '&') text[written++] = text[i++];
                    } else {
                        while (i < last && text[i] != '&') ++i;
                    }
                    mask >>= 1;
                }
            }
            while (i < end) text[written++] = text[i++];
        }
        return written;
    }
}
