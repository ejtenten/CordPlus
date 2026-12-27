"""Replay layout changes on a separate, never executed 102170 copy per worker."""

import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import hashlib
import mmap
from pathlib import Path
import random
import shutil
import struct
import subprocess
import sys
import tempfile


ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / "build"
STOCK = "603a3b6a4b431b7249705f63b1ecaad4e4c4655caa3a886cdf420afd86270a10"
BIAS = 0xC00
REBUILDS = 100


def profiles():
    """Load both build profiles without changing the caller's import path."""
    sys.path.insert(0, str(ROOT / "tools"))
    try:
        import phoenix_101989 as old
        import phoenix_102170 as new
    finally:
        sys.path.pop(0)
    return old, new


def reference():
    """Expected addresses come from the pinned profiles, never from the scanner."""
    old, new = profiles()
    points = {}
    for (rva, _, name), (dest, _, label) in zip(old.WIDGETS, new.WIDGETS, strict=True):
        if label != name:
            raise ValueError(f"Different site order for {name}")
        points[name, f"{rva:08X}"] = f"{dest:08X}"
    points["CategoryCount", f"{old.CATEGORY_COUNT:08X}"] = f"{new.CATEGORY_COUNT:08X}"
    for name, rva in old.SETTINGS.items():
        if rva < old.TEXT_END + BIAS:
            points[name, f"{rva:08X}"] = f"{new.SETTINGS[name]:08X}"
    # Additional validation-only locations are absent from the fixed writer.
    # Pin these separately to the historical comparison of the two stock files.
    extra = {
        "AccountStatus": 0x12B5A9AC, "ProfileModel": 0x115D37E, "ProfileNameHost": 0x1160017,
        "ProfileUser": 0x115E26A, "CompactRow": 0x7E6DECB, "CompactMessage": 0x7E6E6A4,
        "RowAuthor": 0x7F87DD1, "PopupMessage": 0x61BB54D, "DirectRecipient": 0x15ADD2F,
        "HeaderRow": 0x7F7CB2D, "HeaderMessage": 0x7F7C9E2, "HeaderColor": 0x7F7ED1E,
        "ChatFrame": 0x5F0BB40, "AlternateFrame": 0x5F0DBE0, "PanelArray": 0x119EC863,
        "PanelStride": 0x119EC8D8, "WindowSize": 0x119F1BD0, "Damage": 0x119F22D2,
        "Unmerged": 0x119F35E5, "Context": 0x119E5FEF,
    }
    for line in (ROOT / "src/phoenix/phoenix_101989.map").read_text().splitlines()[2:]:
        kind, name, rva, *_ = line.split()
        if kind == "host" and name in extra:
            points[name, rva.upper().zfill(8)] = f"{extra.pop(name):08X}"
    if extra or len(points) != 216:
        raise ValueError("Incomplete stock reference")
    return points


def report(exe, image):
    run = subprocess.run([exe, image], text=True, capture_output=True, check=False)
    if run.returncode not in (0, 1):
        raise RuntimeError(run.stderr or run.stdout)
    points = {}
    for line in run.stdout.splitlines():
        fields = line.split()
        if fields and fields[0] in ("host", "count", "site"):
            if len(fields) != 4 or (fields[1], fields[2]) in points:
                raise ValueError(f"Malformed or repeated point: {line}")
            points[(fields[1], fields[2])] = fields[3]
    if not run.stdout.strip() or (run.returncode == 1 and not points
                                  and "Unrecognized Phoenix image format." not in run.stdout):
        raise RuntimeError(run.stderr or run.stdout or "Empty compatibility report")
    return run.returncode == 0, points, run.stdout


def padding_changes(data, addresses):
    for name in (
        "ChatFrame", "AlternateFrame", "DivHover", "MakeSearch", "ModalAny",
        "TitleBody", "AddHost", "WritableStyle", "WritableRow", "NewRowStyle",
        "MakeLabel", "SvgAny", "DivId", "Notify", "PushChild", "DivNew", "NativeCalendar",
    ):
        value, = (value for (label, _), value in addresses.items() if label == name)
        pos = int(value, 16) - BIAS - 1
        if data[pos] != 0xCC:
            raise ValueError(f"Unexpected padding for {name}")
        yield name, (pos, b"\x90")


def scenarios(data, addresses):
    def offset(name):
        value, = (value for (label, _), value in addresses.items() if label == name)
        return int(value, 16) - BIAS

    def flip(pos):
        return pos, bytes([data[pos] ^ 1])

    # Padding is outside the .pdata function but inside the old search window.
    padding = []
    for name, change in padding_changes(data, addresses):
        padding.append(change)
        yield name, [change], addresses
    yield "all padding", padding, addresses

    call = offset("FrameWithPrompt")
    block = bytearray(data[call - 32:call + 513])
    moved = 0x400400 - 4 - 25 + 32
    displacement = struct.unpack_from("<i", block, 33)[0]
    struct.pack_into("<i", block, 33, displacement - (moved - call))
    relocated = [(moved - 32, block), flip(call)]
    new_map = addresses.copy()
    new_map["FrameWithPrompt", f"{call + BIAS:08X}"] = f"{moved + BIAS:08X}"
    yield "move across read boundary", relocated, new_map
    yield "move and all padding", relocated + padding, new_map

    # None of these may qualify, even if all other dependencies still match.
    entry = offset("DivNew")
    yield "different entry", [flip(entry)], None
    yield "different body after prefix change", [padding[-2], flip(entry + 200)], None
    yield "different function extent", [padding[-2], flip(0x215ED25C + 4)], None
    yield "duplicate function", [padding[-2], (moved, data[entry:entry + 367])], None
    yield "duplicate site", relocated[:1], None
    yield "wrong call destination", [flip(call + 1)], None
    yield "wrong alternate target after padding", [padding[1], flip(offset("AlternateChatTime") + 1)], None
    yield "wrong category count", [flip(offset("CategoryCount"))], None
    yield "different renderer stride", [flip(offset("PanelStride"))], None
    yield "different profile", [flip(offset("ProfileModel"))], None
    yield "different chat header", [flip(offset("HeaderColor"))], None
    yield "different category address", [flip(offset("NextCategory") + 3)], None
    yield "different section flags", [flip(0x1A4)], None
    yield "invalid Guard CF order", [(0x1ADFABFC - 0xC00, bytes(4))], None
    yield "truncated import directory", [(0x164, bytes(4))], None
    for label, field, value in (
        ("entry outside code", 0xA0, 0x900),
        ("entry in alignment bytes", 0xA0, 0x14111FFF),
        ("missing exception directory", 0x118, 0),
        ("short exception directory", 0x11C, 12),
        ("misplaced resource directory", 0x110, 0x1000),
        ("missing relocation table", 0x12C, 0),
        ("import directory outside data", 0x108, 0x1000),
        ("debug directory outside data", 0x130, 0x1000),
        ("TLS outside data", 0x148, 0x1000),
        ("invalid config address", 0x150, 0x7FFFFFFF),
        ("oversized address table", 0x164, 0x7FFFFFF8),
        ("truncated certificate", 0x124, 8),
    ):
        yield label, [(field, struct.pack("<I", value))], None


def rebuilds(data, addresses):
    """Simulate linker moves of whole groups, including overlapping windows.

    Only the regions checked by the resolver are modeled. These are input
    files for a read-only report, not runnable or signed Discord binaries.
    """
    records = [line.split() for line in (ROOT / "src/phoenix/phoenix_101989.map").read_text().splitlines()[2:]]
    entries = {row[1] for row in records if row[0] == "body"}
    spans = []
    for kind, name, rva, left, size, _, _, _, mask, *_ in records:
        if kind == "body":
            continue
        key = name, rva.upper().zfill(8)
        pos = int(addresses[key], 16) - BIAS
        start = pos - int(left)
        operands = set() if mask == "-" else {start + int(i) for i in mask.split(",")}
        spans.append((start, start + int(size), key, kind, operands))
    groups = []
    for start, end, key, kind, operands in sorted(spans):
        if not groups or start > groups[-1][1] + 512:
            groups.append([start, end, [], set()])
        group = groups[-1]
        group[1] = max(group[1], end)
        group[2].append((key, kind))
        group[3].update(operands)
    # Keep runtime-function entries and non-code directories fixed here.
    movable = [group for group in groups if group[0] > 1024 + 256
               and all(key[0] not in entries for key, _ in group[2])]
    padding = [change for _, change in padding_changes(data, addresses)]
    for seed in range(1, REBUILDS + 1):
        rng = random.Random(seed)
        changes, expected, shifts = [], addresses.copy(), {}
        level = (seed - 1) % 20 + 1
        # Last series preserves the internals of both validated chat frames.
        candidates = movable
        if seed > 80:
            fixed = {"ChatTime", "AlternateChatTime", "AlternateTimeTarget"}
            candidates = [g for g in movable if not any(k[0] in fixed for k, _ in g[2])]
        selected = rng.sample(candidates, 3 + level * (len(candidates) - 3) // 20)
        for start, end, keys, _ in selected:
            if seed <= 40 or seed > 80:
                delta = rng.choice((-1, 1)) * rng.randint(1, 16) * 16
            else:
                # Uniform shifts in one direction, then alternating extremes.
                sign = (1 if seed % 2 else -1) if seed <= 60 else (-1 if len(shifts) % 2 else 1)
                delta = sign * (level * 8 if seed <= 60 else 256)
            shifts[start] = delta
            for key, _ in keys:
                expected[key] = f"{int(addresses[key], 16) + delta:08X}"
        # Translate relative references in *both* moved and stationary callers.
        for start, end, keys, operands in groups:
            delta = shifts.get(start, 0)
            block = bytearray(data[start:end])
            for operand in operands:
                old = struct.unpack_from("<i", data, operand)[0]
                target = operand + 4 + old
                shift = next((shifts[a] for a, b, _, _ in selected if a <= target < b), 0)
                struct.pack_into("<i", block, operand - start, old + shift - delta)
            if delta:
                changes.append((start, bytes(end - start)))
            if delta or block != data[start:end]:
                changes.append((start + delta, block))
        count = sum(value != addresses[key] for key, value in expected.items())
        pad_count = 0 if seed <= 20 or 40 < seed <= 60 else rng.randint(1, len(padding))
        changes.extend(rng.sample(padding, pad_count))
        # A relocated interior block is a structural change to its enclosing
        # function. When padding also changed, neither guard can prove it.
        moved = {k[0] for k, value in expected.items() if value != addresses[k]}
        for frame_name, interior in (
            ("ChatFrame", {"ChatTime"}),
            ("AlternateFrame", {"AlternateChatTime"}),
        ):
            key, = (k for k in addresses if k[0] == frame_name)
            before = int(addresses[key], 16) - BIAS - 1
            if moved & interior and (before, b"\x90") in changes:
                expected[key] = "missing"
        plugin = "platform_indicators" if "missing" in expected.values() else None
        yield f"rebuild {seed:02d} ({count} moved, {pad_count} padding)", changes, expected, plugin


def release_cases(data, addresses):
    yield from rebuilds(data, addresses)
    yield from scenarios(data, addresses)
    # Independent expectations for changing the first byte at each stock
    # integration site. Some also cover a required return/continuation.
    # Such changes must fail even when the site has a single owner.
    isolated = {
        "message_logger": "CachedDeletion DeletedStyle MessageReactions MessageActions MessageClick",
        "edit_history": "CachedEdit ReplaceEdit SharedEdit EditedBody",
        "platform_indicators": "ChatTime AlternateChatTime ProfileRow",
        "image_background": "BackgroundScene BackgroundQuads PaintBackground",
        "silent_typing": "Typing",
        "image_zoom": "ImageZoomLimit",
        "better_timestamps": "MessageCalendar MessageClock",
    }
    owners = {name: plugin for plugin, names in isolated.items() for name in names.split()}
    old, new = profiles()
    for (rva, _, name), (dest, raw, _) in zip(old.WIDGETS, new.WIDGETS, strict=True):
        original = f"{rva:08X}"
        pos = dest - BIAS
        if data[pos:pos + len(raw) // 2] != bytes.fromhex(raw):
            raise ValueError(f"Unexpected original bytes at {name} {original}")
        plugin = owners.get(name)
        expected = None
        if plugin:
            expected = addresses.copy()
            expected[name, original] = "missing"
        yield f"site {name} {original}", [(pos, bytes([data[pos] ^ 1]))], expected, plugin


def run_batch(exe, stock, batch):
    counts = Counter()
    with tempfile.TemporaryDirectory(dir=BUILD) as folder:
        image = Path(folder) / "scenario.bin"
        shutil.copyfile(stock, image)
        with stock.open("rb") as file, mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_READ) as data:
            for name, changes, wanted, plugin in batch:
                with image.open("r+b") as scratch:
                    for pos, chunk in changes:
                        scratch.seek(pos)
                        scratch.write(chunk)
                accepted, actual, log = report(exe, image)
                with image.open("r+b") as scratch:
                    for pos, chunk in changes:
                        scratch.seek(pos)
                        scratch.write(data[pos:pos + len(chunk)])
                disabled = [s for s in log.splitlines() if s.startswith("Disabled plugin: ")]
                notices = ["Disabled plugin: " + plugin] if plugin else []
                if (accepted == (wanted is not None) and (wanted is None or actual == wanted)
                        and disabled == notices):
                    status = "partial" if plugin else "matched" if accepted else "rejected"
                    counts[status] += 1
                    print("OK", name, *([plugin] if plugin else []), status, flush=True)
                else:
                    counts["failed"] += 1
                    print("FAIL", name, notices, disabled, log.splitlines()[-1], flush=True)
                    if wanted is not None:
                        print([(key, value, actual.get(key)) for key, value in wanted.items()
                               if actual.get(key) != value], flush=True)
                    print([line for line in log.splitlines() if line.endswith(("ambiguous", "missing"))
                           or line.startswith(("Unexpected", "Inconsistent"))], flush=True)
        with image.open("rb") as file:
            if hashlib.file_digest(file, "sha256").hexdigest() != STOCK:
                raise RuntimeError("Scenario did not restore its scratch image")
    return counts


def replay(exe, stock, cases, workers):
    with stock.open("rb") as source:
        if hashlib.file_digest(source, "sha256").hexdigest() != STOCK:
            raise ValueError("Expected the original Phoenix 2.0.102170")
    expected = reference()
    ok, actual, log = report(exe, stock)
    if not ok or actual != expected:
        raise RuntimeError(log)
    with stock.open("rb") as file, mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_READ) as data:
        batch = []
        unique = set()
        for name, changes, wanted, *owner in cases(data, expected):
            plugin = owner[0] if owner else None
            batch.append((name, changes, wanted, plugin))
            digest = hashlib.sha256()
            for pos, chunk in changes:
                if pos < 0 or pos + len(chunk) > len(data):
                    raise ValueError(f"{name} outside scratch image")
                digest.update(struct.pack("<II", pos, len(chunk)))
                digest.update(chunk)
            if digest.digest() in unique:
                raise ValueError(f"Duplicate scenario: {name}")
            unique.add(digest.digest())
    if cases == release_cases and len(batch) != REBUILDS + 47 + 62:
        raise ValueError("Incomplete release suite")
    with ThreadPoolExecutor(max_workers=workers) as pool:
        runs = [pool.submit(run_batch, exe, stock, batch[i::workers]) for i in range(workers)]
        counts = sum((job.result() for job in runs), Counter())
    failures = counts["failed"]
    passed = counts.total() - failures
    print(f"{counts['matched']} full, {counts['partial']} partial, {counts['rejected']} rejected")
    print(f"{passed} passed, {failures} failed")
    return int(bool(failures))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", type=Path)
    parser.add_argument("stock", type=Path)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--rebuilds", action="store_true", help="combined relocations instead of isolated cases")
    group.add_argument("--release", action="store_true", help="all relocations, edges and individual sites")
    parser.add_argument("--workers", type=int, default=3, choices=range(1, 7))
    args = parser.parse_args()
    cases = release_cases if args.release else rebuilds if args.rebuilds else scenarios
    raise SystemExit(replay(args.report.resolve(), args.stock.resolve(), cases, args.workers))
