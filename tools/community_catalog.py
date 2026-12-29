"""Build the library catalog without importing or executing community code."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import unicodedata

root = Path(__file__).resolve().parents[1] / "community-plugins"
target = root / "catalog.json"
permissions = {"links.removeParams", "links.inspect", "ui.panel", "ui.actions",
               "timers", "storage.local", "client.info", "client.window", "client.pluginCount"}


def valid_access(value):
    names = value.split(",")
    grants = set(names)
    return (len(grants) == len(names) and grants <= permissions
            and ("ui.actions" not in grants or "ui.panel" in grants)
            and not {"links.inspect", "links.removeParams"} <= grants)


def header_value(value):
    # Mirror CommunityPlugin.Parse so a bad submission can't hide the entire library.
    return 1 <= len(value) <= 160 and all(
        ord(c) <= 0xffff and (c == " " or unicodedata.category(c)[0] in "LNP" or unicodedata.category(c) == "Sm")
        for c in value
    )


def catalog():
    if not root.is_dir() or root.is_symlink() or target.is_symlink():
        raise ValueError("Expected a regular community-plugins directory and catalog")
    found = {}
    for file in sorted(root.glob("*/*.plugin.js")):
        path = file.relative_to(root).as_posix()
        if not re.fullmatch(r"[a-z0-9-]+/[A-Za-z0-9_-]+\.plugin\.js", path) or file.is_symlink() or file.parent.is_symlink():
            raise ValueError(f"Invalid plugin path: {path}")
        content = file.read_bytes()
        if len(content) > 65536 or b"\0" in content:
            raise ValueError(f"Expected a UTF-8 plugin up to 64 KB: {path}")
        fields = {}
        settings = set()
        for line in re.split(r"\r\n?|\n", content.decode("utf-8-sig")):
            if not line.startswith("// @"):
                break
            key, _, value = line[4:].partition(" ")
            if not header_value(value):
                raise ValueError(f"Invalid @{key} in {path}")
            if key in {"setting", "range"}:
                if key == "range":
                    option = re.fullmatch(r"([a-z][a-z0-9_]{0,30}) ([0-9]{1,5}) ([0-9]{1,5}) ([0-9]{1,5}) (.{1,55})", value)
                    if option and (int(option[2]) >= int(option[3]) or not int(option[2]) <= int(option[4]) <= int(option[3])):
                        raise ValueError(f"Invalid range in {path}")
                else:
                    option = re.fullmatch(r"([a-z][a-z0-9_]{0,30}) (true|false) (.{1,55})", value)
                if not option or option[1] in settings or len(settings) >= 8:
                    raise ValueError(f"Invalid or duplicate setting in {path}")
                settings.add(option[1])
                continue
            if key in fields:
                raise ValueError(f"Duplicate metadata in {path}")
            fields[key] = value
        if set(fields) != {"name", "id", "author", "version", "description", "permissions"}:
            raise ValueError(f"Invalid metadata: {path}")
        key = fields["id"]
        name, description = fields["name"], fields["description"]
        if (not re.fullmatch(r"[^\W_][\w .-]{0,35}", name) or len(name.encode()) >= 64
                or len(fields["author"]) > 40 or len(description) > 150 or len(description.encode()) >= 192):
            raise ValueError(f"Invalid name, author or description in {path}")
        if (key in found or not valid_access(fields["permissions"])
                or not re.fullmatch("[a-z][a-z0-9_]{1,39}", key)
                or not re.fullmatch(r"[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}", fields["version"])):
            raise ValueError(f"Duplicate ID or unsupported plugin: {path}")
        found[key] = dict(fields, path=path, sha256=hashlib.sha256(content).hexdigest())
    data = json.dumps(list(found.values()), indent=2, ensure_ascii=False) + "\n"
    if len(found) > 128 or len(data.encode()) > 65536:
        raise ValueError("Catalog exceeds the library limit")
    return data


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    result = catalog()
    if args.check:
        if result != target.read_text(encoding="utf-8"):
            raise SystemExit("Run python tools/community_catalog.py to refresh the library.")
    else:
        target.write_text(result, encoding="utf-8", newline="\n")
