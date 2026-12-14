#pragma once

#include "types.hpp"

struct Rc;

extern "C" {
    void Occlude(Div*, Div*);
    void DivId(Div*, Div*, const char*, Word);
    Byte* Interactivity(Div*);
    void PushClick(void*, Rc*, Word*);
}
