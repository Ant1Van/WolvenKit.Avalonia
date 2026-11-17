"""Verify Phase 2.5 outputs and preserve the Foundation integrity checks."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import plistlib
import subprocess
import sys

from build import run
from dependencies import ROOT
from evidence_paths import evidence_directory
from phase2_5_build import PHASE, require_linux, verify_windows_harness


def require(condition, message):
    if not condition:
        raise SystemExit(f"FAIL: {message}")


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def verify_mac():
    output = PHASE / "osx-arm64"
    bundle = output / "WolvenKit.app/Contents"
    mac = bundle / "MacOS"
    binary = output / "build/native/libwkcodec.dylib"
    require(mac.is_dir() and binary.is_file(), "Run the Phase 2.5 macOS build first.")
    plist = plistlib.loads((bundle / "Info.plist").read_bytes())
    require(plist["CFBundleIdentifier"] == "local.wolvenkit.reader.phase2_5", "Unexpected bundle identifier.")
    helper = mac / "wk-macos-supervisor"
    require(helper.is_file() and not helper.is_symlink() and os.access(helper, os.X_OK),
            "Missing executable macOS supervisor.")
    subprocess.check_call(["codesign", "--verify", str(helper)])
    for copy in (output / "build/native/wk-macos-supervisor", output / "app/wk-macos-supervisor",
                 output / "fixtures/lifecycle/wk-macos-supervisor"):
        require(copy.is_file() and sha256(copy) == sha256(helper), "Unexpected staged macOS supervisor.")
    for item in (binary, mac / "WolvenKit.Desktop", helper):
        architecture = subprocess.check_output(["lipo", "-archs", item], text=True).strip()
        require(architecture == "arm64", f"{item.name} is not ARM64-only.")
    exports = subprocess.check_output(["nm", "-gU", binary], text=True).splitlines()
    require({line.split()[-1] for line in exports if line.split()} ==
            {"_Kraken_Decompress", "_WK_LastError", "_WK_LiveAllocationBytes"}, "Unexpected codec exports.")
    require(not (mac / "native").exists(), "The codec must remain under the worker deployment.")
    require(not list(mac.glob("WolvenKit.Codec.*")), "The Desktop deployment must not load the codec assembly.")
    for item in ("WolvenKit.Desktop", "WolvenKit.Desktop.dll", "WolvenKit.Sandbox.dll"):
        require(sha256(mac / item) == sha256(output / "app" / item), f"Unexpected {item} in the bundle.")
    for folder in (output / "worker", mac / "worker"):
        require(sha256(folder / "native/osx-arm64/libwkcodec.dylib") == sha256(binary), "Unexpected staged codec.")
        require(sha256(folder / "WolvenKit.Worker.dll") == sha256(output / "worker/WolvenKit.Worker.dll"),
                "Unexpected staged worker.")
    for path in (mac / "WolvenKit.Desktop.deps.json", mac / "worker/WolvenKit.Worker.deps.json"):
        libraries = json.loads(path.read_text())["libraries"]
        require(not any(name.startswith(("Avalonia.Win32", "Avalonia.X11", "WolvenKit.App/", "WolvenKit.Common/"))
                        for name in libraries), f"Unexpected dependency in {path.name}.")
        if path.name == "WolvenKit.Worker.deps.json":
            require(not any(name.startswith(("Avalonia", "WolvenKit.Sandbox")) for name in libraries),
                    "Unexpected GUI or launcher dependency in Worker.")
    manifest = {str(item.relative_to(output)): sha256(item) for item in
                (binary, helper, mac / "WolvenKit.Desktop", mac / "WolvenKit.Sandbox.dll", mac / "worker/WolvenKit.Worker.dll")}
    with (evidence_directory() / "phase2_5-binaries.json").open("x", encoding="utf-8") as stream:
        json.dump(manifest, stream, indent=2)
    print(f"PASS ARM64 bundle, dependency boundary, staging and native ABI; codec SHA-256 {sha256(binary)}")

    historical = evidence_directory() / "historical"
    historical.mkdir()
    previous = os.environ["WK_EVIDENCE_DIR"]
    try:
        os.environ["WK_EVIDENCE_DIR"] = str(historical)
        run("foundation-integrity", sys.executable, ROOT / "scripts/phase2.py", "verify")
    finally:
        os.environ["WK_EVIDENCE_DIR"] = previous


def verify_linux():
    require_linux()
    output = PHASE / "linux-arm64"
    worker = output / "worker"
    native = worker / "native/linux-arm64"
    codec = native / "libwkcodec.so"
    bridge = native / "libwkspawn.so"
    assembly = worker / "WolvenKit.Worker.dll"
    if not all(item.is_file() for item in (codec, bridge, assembly)):
        raise SystemExit("BLOCKED: build the Linux ARM64 deployment first.")
    for item in (codec, bridge):
        header = item.read_bytes()[:20]
        require(header[:6] == b"\x7fELF\x02\x01" and int.from_bytes(header[18:20], "little") == 183,
                f"{item.name} is not a little-endian ARM64 ELF.")
    exports = subprocess.check_output(["nm", "-D", "--defined-only", codec], text=True).splitlines()
    require({line.split()[-1] for line in exports if line.split()} ==
            {"Kraken_Decompress", "WK_LastError", "WK_LiveAllocationBytes"}, "Unexpected codec exports.")
    deps = json.loads((worker / "WolvenKit.Worker.deps.json").read_text())
    require(deps["runtimeTarget"]["name"].endswith("/linux-arm64"), "Unexpected managed worker target.")
    require(not any(name.startswith(("Avalonia", "WolvenKit.Sandbox")) for name in deps["libraries"]),
            "Unexpected GUI or launcher dependency in Worker.")
    for item in (codec, bridge, assembly):
        print(f"{sha256(item)}  {item.relative_to(output)}")
    print("PASS Linux ARM64 ELF, decoder ABI and managed worker boundary.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform")
    args = parser.parse_args()
    if args.platform == "osx-arm64":
        verify_mac()
    elif args.platform == "linux-arm64":
        verify_linux()
    elif args.platform == "win-x64":
        verify_windows_harness(PHASE / "win-x64/harness")
    else:
        raise SystemExit("BLOCKED: no verified output for the selected platform.")


if __name__ == "__main__":
    main()
