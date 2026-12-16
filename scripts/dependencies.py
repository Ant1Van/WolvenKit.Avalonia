"""Vendored source provenance and local build input checks."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
WORKSPACE = ROOT.parent

# Recorded origin revisions for internalized sources (see THIRD-PARTY-NOTICES.md).
UPSTREAM_ORIGIN_REVISION = "8597a211b1d19d25a667489185843fffccd26322"
KRAKEN_REVISION = "f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1"
SIMDE_REVISION = "e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b"

KRAKEN = ROOT / "native/third_party/kraken"
SIMDE = ROOT / "native/third_party/simde"


def require_files(root, paths):
    for relative in paths:
        if not (root / relative).is_file():
            raise SystemExit(f"BLOCKED: missing required input: {root / relative}.")


def require_native_inputs():
    require_files(KRAKEN, ["SHA256SUMS.json", "kraken.cpp", "kraken.h", "compr_util.h"])
    require_files(SIMDE, ["COPYING", "simde/x86/sse.h", "simde/x86/sse2.h"])
