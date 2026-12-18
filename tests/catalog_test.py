import json
import mmap
from pathlib import Path
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from catalog import catalog
from build_settings import BUILD, ui_changes, link_settings, CF_SIZE, END_OF_SECTIONS
from native_test import verify_switch


def verify_catalog():
    with tempfile.TemporaryDirectory(dir=BUILD) as tmp:
        directory = Path(tmp)
        sample = dict(id="sample", enabled=False, name="A", description="B")
        (directory / "sample.hpp").touch()
        for bad in (
            [sample, sample],
            [dict(sample, id="../sample")],
            [dict(sample, id="missing")],
            [dict(sample, enabled="true")],
            [dict(sample, source="url")],
            [dict(sample, name="")],
        ):
            (directory / "catalog.json").write_text(json.dumps(bad))
            try:
                catalog(directory)
            except ValueError:
                continue
            raise AssertionError(bad)
        (directory / "catalog.json").write_text("[]")
        assert not catalog(directory)


def verify_build(path):
    with open(path, "rb") as file, mmap.mmap(file.fileno(), 0, access=mmap.ACCESS_READ) as image:
        edits, end, bundled = ui_changes(image, BUILD / "fixture")
        assert bundled and end > END_OF_SECTIONS + CF_SIZE
        assert b"Lifecycle probe" in edits[END_OF_SECTIONS]
        assert b"Lifecycle probe" not in link_settings()[0]
        assert 0xC5476C9 - 0xC00 not in edits
        assert 0xC749546 - 0xC00 not in edits
        assert 0x6D6EA2D - 0xC00 not in edits
        for site in (0xC6EFE00, 0xC74D1E9, 0x6BAACA8):
            assert site - 0xC00 not in edits
        for site in (0x27A79F, 0xEE1D7CD, 0xEE1E925, 0xEDF4D1E, 0xEDCDEAB):
            assert site - 0xC00 not in edits
        for site in (0x6D6CEBC, 0x6D6CF69, 0x6D6CFD1, 0x5F00E0A, 0x5F13B4C):
            assert site - 0xC00 not in edits
        assert 0xFEDF5B9 - 0xC00 in edits
        verify_switch(image)
        verify_switch(image, release=True)
    print("OK  closed catalog, built-in integration, no test plugin in release")


if __name__ == "__main__":
    verify_catalog()
    verify_build(sys.argv[1])
