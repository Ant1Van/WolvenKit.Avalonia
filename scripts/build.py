"""Build the framework-dependent macOS ARM64 app bundle and native ARM64 codec."""
import argparse
from pathlib import Path
import os
import platform
import plistlib
import shutil
import subprocess
import sys
import tempfile

from dependencies import ROOT, WORKSPACE, require_files, require_native_inputs

ARTIFACTS = ROOT / "artifacts"
MAC_OUTPUT = ARTIFACTS / "phase2/macos-arm64"
GAME_DEFAULT = Path.home() / "Library/Application Support/Steam/steamapps/common/Cyberpunk 2077/archive/Mac"
GAME_ARCHIVES = ["content/basegame_2_mainmenu.archive", "ep1/lang_en_text.archive"]
CORPUS = WORKSPACE / "evidence/kraken-arm64/segments.tsv"


def run(name, *args):
    result = subprocess.run([sys.executable, str(ROOT / "scripts/command.py"), name, *map(str, args)], cwd=ROOT)
    if result.returncode:
        raise SystemExit(result.returncode)


def require_host():
    if platform.system() != "Darwin" or platform.machine() != "arm64":
        raise SystemExit("BLOCKED: building the macOS app bundle requires macOS ARM64.")
    if sys.version_info < (3, 11):
        raise SystemExit("BLOCKED: Python 3.11 or newer is required.")
    for tool in ("dotnet", "cmake", "ninja", "clang++"):
        if shutil.which(tool) is None:
            raise SystemExit(f"BLOCKED: required build tool not found: {tool}.")


def require_regression_inputs(game):
    require_files(game, GAME_ARCHIVES)
    require_files(CORPUS.parent, [CORPUS.name])


def build_native(asan=False):
    folder = ARTIFACTS / "build" / ("native-asan" if asan else "native")
    name = "native-asan" if asan else "native"
    config = "RelWithDebInfo" if asan else "Release"
    run(f"{name}-final-configure", "cmake", "-S", "native", "-B", folder, "-G", "Ninja",
        f"-DCMAKE_BUILD_TYPE={config}", f"-DWK_ASAN={'ON' if asan else 'OFF'}")
    run(f"{name}-final-build", "cmake", "--build", folder, "--parallel", "2")
    return folder


def native_regression(game):
    asan = build_native(asan=True)
    run("native-asan-final-unit", "env", "ASAN_OPTIONS=detect_leaks=0", "ctest", "--test-dir", asan, "--output-on-failure")
    run("native-asan-regression", "env", "ASAN_OPTIONS=detect_leaks=0", asan / "corpus-tests", CORPUS, game)


def build_bundle(stage, native):
    common = ["-c", "Release", "-m:1", "-nodeReuse:false"]
    app = stage / "app"
    run("desktop-final-build", "dotnet", "build", "src/WolvenKit.Desktop/WolvenKit.Desktop.csproj", *common, "-o", app)
    desktop_codec = app / "native/osx-arm64/libwkcodec.dylib"
    desktop_codec.parent.mkdir(parents=True)
    shutil.copy2(native / "libwkcodec.dylib", desktop_codec)
    shutil.copy2(native / "libwwtools.dylib", app / "libwwtools.dylib")

    bundle = stage / "WolvenKit.app/Contents"
    mac = bundle / "MacOS"
    shutil.copytree(app, mac)
    launcher = mac / "WolvenKit"
    launcher.write_text("""#!/bin/sh
set -eu
here=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
if [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet"
fi
exec "$here/WolvenKit.Desktop" "$@"
""", encoding="utf-8")
    launcher.chmod(0o755)
    resources = bundle / "Resources"
    resources.mkdir(parents=True, exist_ok=True)
    icon_source = ROOT / "src/WolvenKit.Desktop/Assets/WolvenKit.ico"
    if icon_source.is_file():
        run("macos-icon", "sips", "-s", "format", "icns", str(icon_source), "--out", str(resources / "AppIcon.icns"))
    with (bundle / "Info.plist").open("wb") as stream:
        plistlib.dump({
            "CFBundleExecutable": "WolvenKit",
            "CFBundleIdentifier": "local.wolvenkit.reader.phase2",
            "CFBundleName": "WolvenKit",
            "CFBundleDisplayName": "WolvenKit Avalonia",
            "CFBundleIconFile": "AppIcon",
            "CFBundlePackageType": "APPL",
            "CFBundleVersion": "0.1.0",
            "CFBundleShortVersionString": "0.1.0",
            "NSHighResolutionCapable": True,
            "LSMinimumSystemVersion": "27.0",
        }, stream)


def promote(stage, destinations):
    backups = stage / "previous"
    backups.mkdir()
    replaced = []
    try:
        for name, destination in destinations.items():
            destination.parent.mkdir(parents=True, exist_ok=True)
            backup = backups / name
            if destination.exists():
                destination.rename(backup)
            replaced.append((name, destination, backup))
            (stage / name).rename(destination)
    except OSError:
        for name, destination, backup in reversed(replaced):
            if destination.exists():
                destination.rename(stage / name)
            if backup.exists():
                backup.rename(destination)
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build-only", action="store_true", help="Build without the real archive regression.")
    args = parser.parse_args()
    require_host()
    require_native_inputs()
    game = Path(os.environ.get("WK_GAME_ROOT", GAME_DEFAULT)).expanduser().resolve()
    if not args.build_only:
        require_regression_inputs(game)

    ARTIFACTS.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".build-stage-", dir=ARTIFACTS) as folder:
        stage = Path(folder)
        native = build_native()
        if not args.build_only:
            native_regression(game)
        build_bundle(stage, native)
        destinations = {
            "app": MAC_OUTPUT / "app",
            "WolvenKit.app": MAC_OUTPUT / "WolvenKit.app",
        }
        promote(stage, destinations)
    print("Built local app:", MAC_OUTPUT / "WolvenKit.app")


if __name__ == "__main__":
    main()
