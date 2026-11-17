"""Extract the decoder and its two bit-scan helpers from pinned Kraken source."""
import hashlib
import json
from pathlib import Path
import re
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
from dependencies import KRAKEN, KRAKEN_REVISION, SIMDE_REVISION, require_native_inputs


def main():
    require_native_inputs()
    out = Path(sys.argv[1])
    windows = "--windows" in sys.argv[2:]
    out.mkdir(parents=True, exist_ok=True)

    source = (KRAKEN / "kraken.cpp").read_text(encoding="utf-8")
    decoder, separator, _ = source.partition("// The decompressor will write outside of the target buffer.")
    if not separator:
        raise SystemExit("The pinned Kraken decoder boundary was not found.")
    for name in ("compress.h", "compr_kraken.h", "compr_match_finder.h"):
        decoder = decoder.replace(f'#include "{name}"', "")

    helpers = (KRAKEN / "compr_util.h").read_text(encoding="utf-8")
    selected = []
    for name in ("BSF", "BSR"):
        match = re.search(r"static inline uint32 " + name + r"\(uint32 x\) \{.*?\n\}", helpers, re.S)
        if match is None:
            raise SystemExit(f"The pinned Kraken helper {name} was not found.")
        selected.append(match.group())
    decoder = decoder.replace('#include "kraken.h"', '#include "kraken.h"\n' + "\n".join(selected))
    decoder = decoder.replace("Kraken_Decompress(", "WKRaw_Decompress(")
    header = (KRAKEN / "kraken.h").read_text(encoding="utf-8")
    if sys.platform.startswith("linux"):
        apple_guard = '#ifdef __APPLE__\n#include <simde/x86/sse.h>'
        if apple_guard not in header:
            raise SystemExit("The pinned SIMDe include guard was not found.")
        header = header.replace(apple_guard,
            '#if defined(__APPLE__) || (defined(__linux__) && defined(__aarch64__))\n#include <simde/x86/sse.h>', 1)
    header = header.replace("Kraken_Decompress(", "WKRaw_Decompress(").replace('visibility("default")', 'visibility("hidden")')
    header = "\n".join(line for line in header.splitlines() if not line.startswith("EXPORT int Kraken_Compress")) + "\n"
    if windows:
        header = header.replace("#pragma once", "#pragma once\n#include <emmintrin.h>", 1)
        header = re.sub(r"static inline uint32_t _rotl\(uint32_t x, int n\) \{[^}]+\}", "", header, count=1)
        header = header.replace("#if defined(__GNUC__) || defined(__clang__)",
                                "#if defined(__forceinline)\n\t\t// Provided by the Windows toolchain.\n"
                                "\t#elif defined(__GNUC__) || defined(__clang__)", 1)
        header = header.replace("EXPORT int WKRaw_Decompress(", 'extern "C" int WKRaw_Decompress(', 1)

    (out / "decoder.cpp").write_text(decoder, encoding="utf-8")
    (out / "kraken.h").write_text(header, encoding="utf-8")
    manifest = {
        "repository": "https://github.com/WolvenKit/kraken",
        "commit": KRAKEN_REVISION,
        "simde": SIMDE_REVISION,
        "changes": [
            "remove compressor-only includes",
            "exclude compressor/CLI tail",
            "extract only BSF/BSR inline bit-scan helpers from compr_util.h",
            "rename raw decoder export; hide internal symbols",
        ],
        "decoder_sha256": hashlib.sha256(decoder.encode()).hexdigest(),
        "header_sha256": hashlib.sha256(header.encode()).hexdigest(),
    }
    if sys.platform.startswith("linux"):
        manifest["changes"].append("enable existing SIMDe headers on Linux ARM64")
    if windows:
        manifest["changes"].append("use Windows x64 SSE2 headers and toolchain intrinsics; keep raw decoder internal")
    (out / "source-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
