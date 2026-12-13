#!/usr/bin/env python3
"""Bootstrap pinned sibling source checkouts (upstream WolvenKit, and Kraken+SIMDe on ARM64)."""
import argparse
import platform
import subprocess
import sys
from pathlib import Path

from dependencies import (
    KRAKEN,
    KRAKEN_REVISION,
    ROOT,
    SIMDE_REVISION,
    UPSTREAM,
    UPSTREAM_REVISION,
    git,
    require_checkout,
    require_native_inputs,
)

UPSTREAM_URL = "https://github.com/WolvenKit/WolvenKit.git"
KRAKEN_URL = "https://github.com/WolvenKit/kraken.git"


def run(cmd: list[str]) -> None:
    print("$", " ".join(cmd))
    result = subprocess.run(cmd)
    if result.returncode != 0:
        raise SystemExit(result.returncode)


def ensure_repo(path: Path, url: str, revision: str, init_submodules: bool = False) -> None:
    if not path.exists():
        path.parent.mkdir(parents=True, exist_ok=True)
        run(["git", "clone", url, str(path)])
    else:
        status = git(path, "status", "--porcelain", "--untracked-files=no", "--ignore-submodules=untracked")
        if status.returncode == 0 and status.stdout.strip():
            raise SystemExit(f"BLOCKED: {path} has uncommitted tracked changes; refusing to overwrite.")
        head = git(path, "rev-parse", "HEAD")
        if head.returncode == 0 and head.stdout.strip() == revision:
            print(f"OK {path} already at {revision[:12]}")
            if init_submodules:
                run(["git", "-C", str(path), "submodule", "update", "--init", "--recursive"])
            return
        run(["git", "-C", str(path), "fetch", "origin"])

    run(["git", "-C", str(path), "checkout", revision])
    if init_submodules:
        run(["git", "-C", str(path), "submodule", "update", "--init", "--recursive"])


def is_arm64() -> bool:
    machine = platform.machine().lower()
    return machine in ("arm64", "aarch64")


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Clone or update pinned sibling repositories required to build WolvenKit Avalonia."
    )
    parser.add_argument(
        "--with-native",
        action="store_true",
        help="Also fetch Kraken + SIMDe native codec sources (enabled automatically on ARM64).",
    )
    parser.add_argument(
        "--check",
        action="store_true",
        help="Verify existing checkouts match pinned revisions without modifying anything.",
    )
    args = parser.parse_args()
    need_native = args.with_native or is_arm64()

    if args.check:
        require_checkout(UPSTREAM, UPSTREAM_REVISION)
        print(f"OK upstream at {UPSTREAM_REVISION[:12]}")
        if need_native:
            require_native_inputs()
            print(f"OK native-audit/candidate-A at {KRAKEN_REVISION[:12]} (simde {SIMDE_REVISION[:12]})")
        return 0

    ensure_repo(UPSTREAM, UPSTREAM_URL, UPSTREAM_REVISION)
    require_checkout(UPSTREAM, UPSTREAM_REVISION)

    if need_native:
        ensure_repo(KRAKEN, KRAKEN_URL, KRAKEN_REVISION, init_submodules=True)
        simde_dir = KRAKEN / "simde"
        if simde_dir.is_dir():
            simde_head = git(simde_dir, "rev-parse", "HEAD")
            if simde_head.returncode != 0 or simde_head.stdout.strip() != SIMDE_REVISION:
                run(["git", "-C", str(simde_dir), "checkout", SIMDE_REVISION])
        require_native_inputs()

    print("\nBootstrap complete! Next steps:")
    if sys.platform == "darwin" and is_arm64():
        print("  python3 scripts/wolvenkit.py build")
        print("  python3 scripts/wolvenkit.py verify")
        print("  python3 scripts/wolvenkit.py run")
    else:
        print(f"  dotnet build {UPSTREAM / 'WolvenKit.RED4' / 'WolvenKit.RED4.csproj'} -c Release")
        if need_native:
            print("  cmake -S native -B artifacts/build/native -G Ninja -DCMAKE_BUILD_TYPE=Release")
            print("  cmake --build artifacts/build/native")
        print(
            f"  dotnet run --project {ROOT / 'src' / 'WolvenKit.Desktop' / 'WolvenKit.Desktop.csproj'} "
            f"-c Release -p:WolvenKitBinaryRoot=\"{UPSTREAM}\""
        )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
