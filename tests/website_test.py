"""Verify the local WebPage after copying a release. No network or installer launch."""

import argparse
import hashlib
import json
import re
import subprocess
from html import unescape
from pathlib import Path
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
SITE = ROOT.parent / "WebPage"


def check_site(php: str) -> None:
    identity = ElementTree.parse(ROOT / "src/app.manifest").find("{*}assemblyIdentity")
    major, minor, build, revision = map(int, identity.attrib["version"].split("."))
    version = f"{major}.{minor}.{build}" + (f".{revision}" if revision else "")
    display = version if build or revision else f"{major}.{minor}"
    name = "CordPlus-" + version.replace(".", "_") + ".exe"
    local = ROOT / name
    package = SITE / "downloads" / name
    digest = hashlib.sha256(local.read_bytes()).hexdigest()
    assert hashlib.sha256(package.read_bytes()).hexdigest() == digest, "Installer copies differ"

    static = json.loads((SITE / "api/version.json").read_text(encoding="utf-8"))
    live = json.loads(subprocess.check_output([php, str(SITE / "api/version.php")]))
    assert live.pop("live") is True and live == static, "PHP selects a different release"
    assert static["version"] == version and static["downloadUrl"] == "/downloads/" + name
    assert static["size"] == local.stat().st_size and static["sha256"] == digest
    assert (static["platform"], static["architecture"]) == ("windows", "x64")
    assert static["discordPhoenix"] in static["discordPhoenixVersions"]

    catalog = json.loads((ROOT / "plugins/catalog.json").read_text(encoding="utf-8-sig"))
    expected = [entry["name"] for entry in catalog]
    symbols = {node.get("id") for node in ElementTree.parse(SITE / "images/icons.svg").iter()}
    for section in ("", "download", "plugins", "faq"):
        page = (SITE / section / "index.html").read_text(encoding="utf-8")
        for data in re.findall(r'<script type="application/ld\+json">(.*?)</script>', page, re.S):
            json.loads(data)
        for link in re.findall(r'(?:href|src)="(/[^"]*)"', page):
            path, _, anchor = link[1:].partition("#")
            target = SITE / path
            assert (target / "index.html" if target.is_dir() else target).is_file(), link
            if path == "images/icons.svg":
                assert anchor in symbols, link
        if section != "faq":
            assert f"data-version>v{display}<" in page, section
        if section in ("", "download"):
            assert f'href="/downloads/{name}" download data-installer' in page, section
            assert f'data-size>{(static["size"] + 512) // 1024} KiB<' in page, section
        if section == "plugins":
            assert [unescape(h) for h in re.findall(r"<h2>(.*?)</h2>", page)] == expected

    print(f"OK  {name}, SHA-256, PHP, static metadata, HTML, icons and {len(catalog)} plugins")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--php", default="php", help="Path to the PHP CLI")
    check_site(parser.parse_args().php)
