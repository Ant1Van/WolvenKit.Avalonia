"""Pinned source inputs shared by the managed and native build tools."""
import os
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[1]
WORKSPACE = ROOT.parent
UPSTREAM = WORKSPACE / "upstream"
UPSTREAM_REVISION = "8597a211b1d19d25a667489185843fffccd26322"
KRAKEN = WORKSPACE / "native-audit/candidate-A"
KRAKEN_REVISION = "f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1"
SIMDE_REVISION = "e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b"


def git(path, *args):
    return subprocess.run(
        ["git", "-C", str(path), *args],
        env={**os.environ, "GIT_OPTIONAL_LOCKS": "0"},
        capture_output=True,
        text=True,
    )


def require_checkout(path, revision):
    if not path.is_dir():
        raise SystemExit(f"BLOCKED: missing source checkout: {path} (expected {revision}).")
    top = git(path, "rev-parse", "--show-toplevel")
    if top.returncode or Path(top.stdout.strip()).resolve() != path.resolve():
        raise SystemExit(f"BLOCKED: {path} must be a checkout at {revision}.")
    head = git(path, "rev-parse", "HEAD")
    if head.returncode or head.stdout.strip() != revision:
        raise SystemExit(f"BLOCKED: {path} must be at {revision}; found {head.stdout.strip() or 'no HEAD'}.")
    status = git(path, "status", "--porcelain", "--untracked-files=no", "--ignore-submodules=untracked")
    if status.returncode or status.stdout.strip():
        raise SystemExit(f"BLOCKED: tracked files or submodule revisions differ in {path}.")


def require_files(root, paths):
    for relative in paths:
        if not (root / relative).is_file():
            raise SystemExit(f"BLOCKED: missing required input: {root / relative}.")


def require_native_inputs():
    require_checkout(KRAKEN, KRAKEN_REVISION)
    require_checkout(KRAKEN / "simde", SIMDE_REVISION)
    require_files(KRAKEN, ["kraken.cpp", "kraken.h", "compr_util.h", "simde/simde/x86/sse.h", "simde/simde/x86/sse2.h"])
