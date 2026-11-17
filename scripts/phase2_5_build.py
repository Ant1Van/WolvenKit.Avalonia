"""Build Phase 2.5 development outputs in separate platform directories."""
import argparse
import os
import platform
import plistlib
import shutil
import json
import struct
from pathlib import Path
import sys
import tempfile

from build import build_bundle, build_upstream, promote, require_host, run
from dependencies import ROOT, UPSTREAM, UPSTREAM_REVISION, require_checkout, require_native_inputs

PHASE = ROOT / "artifacts/phase2.5"


def build_native(output, asan=False):
    folder = output / "build" / ("native-asan" if asan else "native")
    suffix = "-asan" if asan else ""
    run(f"native{suffix}-configure", "cmake", "-S", ROOT / "native", "-B", folder, "-G", "Ninja",
        f"-DCMAKE_BUILD_TYPE={'RelWithDebInfo' if asan else 'Release'}", f"-DWK_ASAN={'ON' if asan else 'OFF'}")
    run(f"native{suffix}-build", "cmake", "--build", folder, "--parallel", "2")
    return folder


def build_mac():
    require_host()
    require_checkout(UPSTREAM, UPSTREAM_REVISION)
    require_native_inputs()
    output = PHASE / "osx-arm64"
    output.mkdir(parents=True, exist_ok=True)
    run("prepare-reuse", sys.executable, ROOT / "scripts/prepare_reuse.py")
    native = build_native(output)
    with tempfile.TemporaryDirectory(prefix=".stage-", dir=output) as directory:
        stage = Path(directory)
        upstream = build_upstream(stage)
        build_bundle(stage, upstream, native)
        run("lifecycle-fixture", "dotnet", "build", "tests/SandboxLifecycleProbe/SandboxLifecycleProbe.csproj",
            "-c", "Release", "-m:1", "-nodeReuse:false", "-o", stage / "fixtures/lifecycle")
        shutil.copy2(native / "wk-macos-supervisor", stage / "fixtures/lifecycle")
        plist = stage / "WolvenKit.app/Contents/Info.plist"
        info = plistlib.loads(plist.read_bytes())
        info["CFBundleIdentifier"] = "local.wolvenkit.reader.phase2_5"
        plist.write_bytes(plistlib.dumps(info))
        promote(stage, {name: output / destination for name, destination in
                        {"worker": "worker", "fixtures": "fixtures", "app": "app",
                         "WolvenKit.app": "WolvenKit.app", "upstream": "upstream-build"}.items()})
    run("solution", "dotnet", "build", "WolvenKit.Phase2_5.slnx", "-c", "Release", "-m:1", "-nodeReuse:false",
        f"-p:WolvenKitBinaryRoot={output / 'upstream-build'}")
    print(f"BUILD PASS: {output.relative_to(ROOT)}/WolvenKit.app")


def require_linux():
    if platform.system() != "Linux" or platform.machine() != "aarch64" or os.geteuid() == 0:
        raise SystemExit("BLOCKED: run this lane as an unprivileged Linux ARM64 user.")


def build_linux():
    require_linux()
    require_checkout(UPSTREAM, UPSTREAM_REVISION)
    require_native_inputs()
    output = PHASE / "linux-arm64"
    output.mkdir(parents=True, exist_ok=True)
    native = build_native(output)
    build_native(output, asan=True)
    with tempfile.TemporaryDirectory(prefix=".stage-", dir=output) as directory:
        stage = Path(directory)
        upstream = build_upstream(stage)
        run("linux-worker", "dotnet", "publish", "src/WolvenKit.Worker/WolvenKit.Worker.csproj",
            "-c", "Release", "-r", "linux-arm64", "--self-contained", "false", "-p:UseAppHost=false",
            f"-p:WolvenKitBinaryRoot={upstream}", "-o", stage / "worker")
        run("linux-harness", "dotnet", "build", "tests/LinuxSandboxHarness/LinuxSandboxHarness.csproj",
            "-c", "Release", "-o", stage / "harness")
        for deployment in ("worker", "harness"):
            libraries = stage / deployment / "native/linux-arm64"
            libraries.mkdir(parents=True)
            shutil.copy2(native / "libwkspawn.so", libraries)
        shutil.copy2(native / "libwkcodec.so", stage / "worker/native/linux-arm64")
        promote(stage, {name: output / destination for name, destination in
                        {"worker": "worker", "harness": "harness", "upstream": "upstream-build"}.items()})
    print("BUILD PASS: Linux ARM64 native decoder, descriptor bridge, managed Worker and harness.")


def verify_windows_harness(output):
    host = output / "WolvenKit.WindowsSandboxHarness.exe"
    data = host.read_bytes()
    header = struct.unpack_from("<I", data, 0x3C)[0]
    if data[:2] != b"MZ" or data[header:header + 4] != b"PE\0\0" or struct.unpack_from("<H", data, header + 4)[0] != 0x8664:
        raise SystemExit("FAIL: Windows harness apphost is not PE x64.")
    deps = json.loads((output / "WolvenKit.WindowsSandboxHarness.deps.json").read_text())
    if not deps["runtimeTarget"]["name"].endswith("/win-x64"):
        raise SystemExit("FAIL: Windows harness does not target win-x64.")
    if any(path.suffix in {".dylib", ".so"} for path in output.rglob("*")):
        raise SystemExit("FAIL: unexpected non-Windows native asset in harness.")
    print("BUILD PASS: PE x64 managed harness; Windows runtime remains untested.")


def build_windows():
    require_host()
    output = PHASE / "win-x64"
    output.mkdir(parents=True, exist_ok=True)
    mac_upstream = PHASE / "osx-arm64/upstream-build"
    if not (mac_upstream / "WolvenKit.RED4/bin/Release/net10.0/WolvenKit.RED4.dll").is_file():
        raise SystemExit("BLOCKED: build the verified macOS Core/RED4 inputs first.")
    with tempfile.TemporaryDirectory(prefix=".stage-", dir=output) as directory:
        stage = Path(directory)
        run("windows-harness", "dotnet", "publish", "tests/WindowsSandboxHarness/WindowsSandboxHarness.csproj",
            "-c", "Release", "-r", "win-x64", "--self-contained", "false", "-o", stage / "harness")
        verify_windows_harness(stage / "harness")
        run("windows-worker", "dotnet", "publish", "src/WolvenKit.Worker/WolvenKit.Worker.csproj",
            "-c", "Release", "-r", "win-x64", "--self-contained", "false", "-p:UseAppHost=false",
            f"-p:WolvenKitBinaryRoot={mac_upstream}", "-o", stage / "worker")
        if any(path.suffix in {".dylib", ".so"} for path in (stage / "worker").rglob("*")):
            raise SystemExit("FAIL: unexpected POSIX native asset in Windows worker.")
        promote(stage, {name: output / name for name in ("harness", "worker")})
    print("BUILD PASS: win-x64 managed Worker; native decoder and sandbox runtime remain untested.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform")
    parser.add_argument("--lane", choices=["harness"])
    args = parser.parse_args()
    if args.platform == "osx-arm64" and not args.lane:
        build_mac()
    elif args.platform == "linux-arm64" and not args.lane:
        build_linux()
    elif args.platform == "win-x64" and args.lane == "harness":
        build_windows()
    else:
        raise SystemExit("BLOCKED: the selected Phase 2.5 build lane is unavailable.")


if __name__ == "__main__":
    main()
