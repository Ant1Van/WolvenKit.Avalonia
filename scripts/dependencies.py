"""Vendored source provenance and local build input checks."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
WORKSPACE = ROOT.parent

# Recorded origin revisions for internalized sources (see THIRD-PARTY-NOTICES.md).
UPSTREAM_ORIGIN_REVISION = "0ec593aa569ed90e91ea54e7abf353135740233b"
KRAKEN_REVISION = "f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1"
SIMDE_REVISION = "e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b"
WWTOOLS_REVISION = "d02809ac264af49ff5ecf17d4beca278c2b16f71"
LIBOGG_REVISION = "06a5e0262cdc28aa4ae6797627a783b5010440f0"
LIBVORBIS_REVISION = "84c023699cdf023a32fa4ded32019f194afcdad0"

KRAKEN = ROOT / "native/third_party/kraken"
SIMDE = ROOT / "native/third_party/simde"
WWTOOLS = ROOT / "native/third_party/wwtools"


def require_files(root, paths):
    for relative in paths:
        if not (root / relative).is_file():
            raise SystemExit(f"BLOCKED: missing required input: {root / relative}.")


def require_native_inputs():
    require_files(KRAKEN, ["SHA256SUMS.json", "kraken.cpp", "kraken.h", "compr_util.h"])
    require_files(SIMDE, ["COPYING", "simde/x86/sse.h", "simde/x86/sse2.h"])
    require_files(WWTOOLS, [
        "LICENSE",
        "LICENSE-ww2ogg",
        "src/ww2ogg/ww2ogg.cpp",
        "src/revorb/revorb.cpp",
        "libogg/COPYING",
        "libogg/src/framing.c",
        "libvorbis/COPYING",
        "libvorbis/lib/info.c",
    ])
