"""Generate direct calls to the developer's explicitly selected C++ units."""

import json
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]


FIELDS = {"id", "name", "description", "enabled"}
MAX_PLUGINS = 64
PLUGIN_ID = re.compile(r"[a-z][a-z0-9_]{0,39}")


def catalog(folder: Path) -> list[dict]:
    entries = json.loads((folder / "catalog.json").read_text(encoding="utf-8-sig"))
    if not isinstance(entries, list) or len(entries) > MAX_PLUGINS:
        raise ValueError("catalog.json must be an array of up to 64 built-ins")
    seen = set()
    for spec in entries:
        if not isinstance(spec, dict) or set(spec) != FIELDS:
            raise ValueError("Expected id, name, description and enabled")
        key = spec["id"]
        if not PLUGIN_ID.fullmatch(key) or key in seen:
            raise ValueError(f"Invalid or duplicate plugin id: {key}")
        seen.add(key)
        if not isinstance(spec["enabled"], bool):
            raise ValueError("enabled must be a boolean")
        for field, limit in [("name", 64), ("description", 180)]:
            s = spec[field]
            if not isinstance(s, str) or not s.strip() or not s.isprintable() or len(s) > limit:
                raise ValueError(f"Invalid {field} for {key}")
        if not (folder / (key + ".hpp")).is_file():
            raise ValueError(f"Missing built-in {key}.hpp")
    return entries


def generate(folder: Path, output: Path, selected=None) -> None:
    entries = catalog(folder)
    if selected is not None:
        entries = [spec for spec in entries if spec["id"] in selected]
        if len(entries) != len(selected):
            raise ValueError("Unknown plugin in Phoenix profile")
    lines = [
        "// Automatically generated. Edit plugins/catalog.json instead.",
        f"#define CP_COUNT {len(entries)}",
    ]
    for spec in entries:
        lines.append(f'#include "{spec["id"]}.hpp"')
    lines.append("#define CP_EACH(X) " + chr(92))
    for i, spec in enumerate(entries):
        name, desc = (json.dumps(spec[k], ensure_ascii=False) for k in ("name", "description"))
        flag = "true" if spec["enabled"] else "false"
        lines.append(f"  X({i}, {spec['id']}, {name}, {desc}, {flag}) " + chr(92))
    output.write_text("\n".join(lines) + "\n\n", encoding="utf-8")
    print(f"Bundled plugins: {len(entries)}")


if __name__ == "__main__":
    generate(
        Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "plugins",
        Path(sys.argv[2]) if len(sys.argv) > 2 else ROOT / "build" / "catalog.inc",
    )
