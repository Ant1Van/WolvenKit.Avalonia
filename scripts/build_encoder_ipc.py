"""Build the separate macOS ARM64 encoder-enabled app bundle."""
import argparse
import hashlib
import os
from pathlib import Path
import plistlib
import shutil
import subprocess
import sys
import tempfile

from build import build_bundle, build_upstream, promote, require_host, run
from dependencies import KRAKEN, ROOT, UPSTREAM, UPSTREAM_REVISION, require_checkout, require_native_inputs

OUTPUT = ROOT / "artifacts/phase3/osx-arm64"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--validation", action="store_true")
    args = parser.parse_args()
    output = OUTPUT / "validation" if args.validation else OUTPUT
    require_host()
    require_checkout(UPSTREAM, UPSTREAM_REVISION)
    require_native_inputs()
    output.mkdir(parents=True, exist_ok=True)
    if "WK_EVIDENCE_DIR" not in os.environ:
        from evidence_paths import new_run_path
        os.environ["WK_EVIDENCE_DIR"] = new_run_path()
    run("prepare-reuse", sys.executable, ROOT / "scripts/prepare_reuse.py")
    with tempfile.TemporaryDirectory(dir=output, prefix=".stage-") as folder:
        stage = Path(folder)
        native = ROOT / "native/encoder"
        encoder = stage / "wk-kraken-encoder"
        run("prepare-encoder", sys.executable, native / "prepare.py", KRAKEN, stage / "encoder-source")
        run("configure-encoder", "cmake", "-S", stage / "encoder-source", "-B", stage / "encoder-build",
            "-DCMAKE_POLICY_VERSION_MINIMUM=3.5", "-DCMAKE_BUILD_TYPE=Release")
        run("build-encoder", "cmake", "--build", stage / "encoder-build", "--target", "kraken_static", "--parallel", "6")
        run("link-encoder", "clang++", "-std=c++17", "-arch", "arm64", "-O2", native / "main.cpp",
            native / "encode.cpp", stage / "encoder-build/bin/CMake/libkraken_static.a", "-o", encoder)
        if subprocess.check_output(["lipo", "-archs", encoder], text=True).strip() != "arm64":
            raise SystemExit("Encoder must be ARM64 only.")
        digest = hashlib.sha256(encoder.read_bytes()).hexdigest()
        manifest = stage / "encoder.sha256"
        manifest.write_text(digest + "\n")
        upstream = build_upstream(stage)
        decoder = stage / "read-build"
        run("configure-read-deployment", "cmake", "-S", ROOT / "native", "-B", decoder, "-G", "Ninja",
            "-DCMAKE_BUILD_TYPE=Release", "-DWK_ASAN=OFF")
        run("build-read-deployment", "cmake", "--build", decoder, "--target", "wkcodec", "wk-macos-supervisor")
        build_bundle(stage, upstream, decoder)
        # The read deployment was built with the original Core. Patch only a separate export.
        core_stage = stage / "desktop-core"
        core_stage.mkdir()
        app_core = build_upstream(core_stage, prepare=patch_core, log_prefix="desktop-core")
        run("encoder-desktop", "dotnet", "build", "src/WolvenKit.Desktop/WolvenKit.Desktop.csproj",
            "-c", "Release", "-m:1", "-nodeReuse:false", f"-p:WolvenKitBinaryRoot={app_core}",
            "-p:EnableEncoderIpc=true", f"-p:EncoderIpcValidation={str(args.validation).lower()}",
            f"-p:EncoderDigestFile={manifest}", "-o", stage / "app")
        for name in ("kraken.dll", "libkraken.so", "libkraken.dylib",
                     "wwtools.dll", "libwwtools.so", "libwwtools.dylib"):
            (stage / "app" / name).unlink(missing_ok=True)
        mac = stage / "WolvenKit.app/Contents/MacOS"
        shutil.copytree(stage / "app", mac, dirs_exist_ok=True)
        for target in (stage / "app", mac):
            (target / "encoder").mkdir()
            installed = target / "encoder" / encoder.name
            shutil.copy2(encoder, installed)
            if hashlib.sha256(installed.read_bytes()).hexdigest() != digest:
                raise SystemExit("Encoder staging hash mismatch.")
        plist = stage / "WolvenKit.app/Contents/Info.plist"
        info = plistlib.loads(plist.read_bytes())
        info["CFBundleIdentifier"] = "local.wolvenkit.encoder.phase3"
        plist.write_bytes(plistlib.dumps(info))
        shutil.copy2(stage / "encoder-source/research-manifest.json", stage / "encoder-source-manifest.json")
        promote(stage, {name: output / name for name in (
            "app", "worker", "WolvenKit.app", "encoder.sha256", "encoder-source-manifest.json")})
        print(f"ARM64 encoder SHA-256 {digest}")
        print(output / "WolvenKit.app")


def patch_core(path):
    source = path / "WolvenKit.Core/Compression/KrakenNative.cs"
    original = source.read_bytes()
    old = b"    public static int Compress(byte[] buffer, byte[] outputBuffer, int level)\r\n        => Kraken_Compress(buffer, buffer.Length, outputBuffer, level);"
    new = (b"    public static System.Threading.AsyncLocal<System.Func<byte[], byte[], int, int>?> Encoder { get; } = new();\r\n\r\n"
           b"    public static int Compress(byte[] buffer, byte[] outputBuffer, int level)\r\n"
           b"        => Encoder.Value is { } encode\r\n"
           b"            ? encode(buffer, outputBuffer, level)\r\n"
           b"            : Kraken_Compress(buffer, buffer.Length, outputBuffer, level);")
    if original.count(old) != 1:
        raise SystemExit("Pinned Core compression endpoint does not match.")
    source.write_bytes(original.replace(old, new))


if __name__ == "__main__":
    main()
