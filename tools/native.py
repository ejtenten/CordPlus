"""Resolve the two CordPlus x64 COFF objects. Accept only PC- or image-relative code
and immutable literals, with a closed set of Phoenix and Windows bindings.
"""

from struct import unpack_from, pack_into


def link(objects, origin, imports, host_fixups=None, portable_fixups=None):
    code = bytearray()
    public = dict(imports)
    fixups = []
    for path in objects:
        obj = path.read_bytes()
        machine, parts, _, symbols, count = unpack_from("<HHIII", obj)
        if machine != 0x8664:
            raise ValueError(f"{path} must be Windows x64")
        offsets = {}
        names, local = {}, {}
        for i in range(parts):
            name, size, data, relocs, _, entries, _, flags = unpack_from("<8s8xIIIIHHI", obj, 20 + i * 40)
            if not size:
                continue
            if name.startswith((b".bss", b".data")):
                raise ValueError("Place mutable plugin state in PluginState")
            if not name.startswith((b".text", b".rdata")):
                continue
            boundary = max(16, 1 << max(0, ((flags >> 20) & 15) - 1))
            code.extend(bytes(-len(code) % boundary))
            offsets[i + 1] = len(code)
            for j in range(entries):
                offset, symbol, kind = unpack_from("<IIH", obj, relocs + j * 10)
                if not 3 <= kind <= 9 or offset + 4 > size:
                    raise ValueError(f"Unsupported AMD64 relocation {kind} in {path}")
                fixups.append((len(code) + offset, names, local, symbol, kind))
            code.extend(obj[data : data + size])
        i = 0
        while i < count:
            key, value, section, _, scope, aux = unpack_from("<8sIhHBB", obj, symbols + i * 18)
            if key[:4] == bytes(4):
                pos = symbols + count * 18 + unpack_from("<I", key, 4)[0]
                key = obj[pos : obj.index(b"\0", pos)]
            name = names[i] = key.rstrip(b"\0").decode("ascii")
            if section in offsets:
                local[i] = origin + offsets[section] + value
                if scope == 2:
                    if name in public:
                        raise ValueError(f"Duplicate symbol {name}")
                    public[name] = local[i]
            i += 1 + aux
    for pos, names, local, symbol, kind in fixups:
        target = 0 if names[symbol] == "__ImageBase" else local.get(symbol, public.get(names[symbol]))
        if target is None:
            raise ValueError(f"Unresolved symbol {names[symbol]}")
        (addend,) = unpack_from("<i", code, pos)
        if host_fixups is not None and symbol not in local and names[symbol] in imports:
            host_fixups.append((pos, target))
        if portable_fixups is not None:
            # Local REL32 references move with the code. Image-relative
            # tables, __ImageBase and all external references need rebasing.
            if kind == 3 or target < origin:
                portable_fixups.append((pos, target, int(kind != 3)))
        # MSVC addresses indexed tables via __ImageBase + ADDR32NB (an RVA).
        # REL32 through REL32_5 use the end of the instruction instead.
        relative_to = 0 if kind == 3 else origin + pos + kind
        pack_into("<i", code, pos, target + addend - relative_to)
    return bytes(code), public
