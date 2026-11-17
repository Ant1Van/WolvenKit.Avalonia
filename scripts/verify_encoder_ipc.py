"""Verify a packaged macOS encoder app using an archive and local extracted CR2W files."""
import argparse
import hashlib
from pathlib import Path
import shutil
import struct
import subprocess

from build import ARTIFACTS, require_host
from dependencies import ROOT, UPSTREAM, UPSTREAM_REVISION, require_checkout, require_native_inputs


def file_stamp(path):
    return hashlib.sha256(path.read_bytes()).hexdigest(), path.stat().st_mtime_ns


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("inputs", type=Path)
    parser.add_argument("scratch", type=Path)
    args = parser.parse_args()
    require_host()
    require_checkout(UPSTREAM, UPSTREAM_REVISION)
    require_native_inputs()
    archive = args.archive.resolve(strict=True)
    inputs = args.inputs.resolve(strict=True)
    scratch = args.scratch.resolve()
    scratch.mkdir()
    fixtures = scratch / "fixtures"
    fixtures.mkdir()
    before = {path: file_stamp(path) for path in [archive, *inputs.iterdir()] if path.is_file()}

    output = ARTIFACTS / "phase3/osx-arm64"
    product = output / "WolvenKit.app/Contents/MacOS"
    validation = output / "validation/WolvenKit.app/Contents/MacOS"
    baseline = ARTIFACTS / "phase2.5/osx-arm64/worker/native/osx-arm64/libwkcodec.dylib"
    decoder = file_stamp(baseline)[0]
    for root, stage in ((product, output), (validation, output / "validation")):
        encoder = root / "encoder/wk-kraken-encoder"
        assert file_stamp(encoder)[0] == (stage / "encoder.sha256").read_text().strip()
        assert subprocess.check_output(["lipo", "-archs", encoder], text=True).strip() == "arm64"
        subprocess.run(["codesign", "--verify", encoder], check=True)
        assert not (root / "libkraken.dylib").exists()
        assert not (root / "worker/encoder").exists()
        assert file_stamp(root / "worker/native/osx-arm64/libwkcodec.dylib")[0] == decoder
        assert (root / "WolvenKit.Core.dll").read_bytes() != (root / "worker/WolvenKit.Core.dll").read_bytes()
        print(f"PASS bundle identity, ARM64, encoder exclusion from Worker and unchanged decoder {decoder}", flush=True)

    encoder = product / "encoder/wk-kraken-encoder"
    def header(version, level, length):
        return struct.pack("<BBI", version, level, length)
    for frame in (b"", b"\x01", header(2, 4, 1), header(1, 8, 1), header(1, 4, 0),
                  header(1, 4, 4194305), header(1, 4, 2) + b"a", header(1, 4, 1) + b"ab"):
        result = subprocess.run([encoder], input=frame, capture_output=True, check=True, timeout=5)
        assert result.stdout == header(1, 1, 0)
    print("PASS 8 malformed native requests", flush=True)

    fixture = scratch / "fixture"
    subprocess.run(["clang++", "-std=c++17", "-arch", "arm64", ROOT / "native/encoder/ipc_fixture.cpp", "-o", fixture], check=True)
    for mode in ("truncated", "trailing", "length", "status", "version", "exit", "rejected", "stderr", "hang", "crash"):
        shutil.copy2(fixture, fixtures / mode)
    source = scratch / "ordinary.bin"
    destination = scratch / "ordinary.kraken"
    source.write_bytes(b"Kraken IPC " * 1000)
    subprocess.run([product / "WolvenKit", "--kraken-encode", source, destination], check=True, timeout=30)
    assert 0 < destination.stat().st_size < source.stat().st_size
    print(f"PASS normal bundle {source.stat().st_size} -> {destination.stat().st_size} bytes", flush=True)
    subprocess.run([validation / "WolvenKit", "--kraken-validate-ipc", archive, inputs, scratch / "writers", fixtures],
                   check=True, timeout=180)
    for path, stamp in before.items():
        assert file_stamp(path) == stamp, path
    assert file_stamp(baseline)[0] == decoder
    require_checkout(UPSTREAM, UPSTREAM_REVISION)
    require_native_inputs()
    print("PASS source inputs, pins and deployed decoder unchanged", flush=True)


if __name__ == "__main__":
    main()
