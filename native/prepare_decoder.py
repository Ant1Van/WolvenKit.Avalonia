"""Prepare pinned Kraken decoder + compressor sources with verified ASan and error-return fixes."""
import hashlib
import json
from pathlib import Path
import re
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
from dependencies import KRAKEN, KRAKEN_REVISION, SIMDE_REVISION, require_native_inputs

KRAKEN_HEADERS = [
    "bits_rev_table.h",
    "log_lookup.h",
    "qsort.h",
    "compr_util.h",
    "compress.h",
    "compr_match_finder.h",
    "compr_leviathan.h",
    "compr_kraken.h",
    "compr_entropy.h",
    "match_hasher.h",
    "kraken.h",
]

KRAKEN_SOURCES = [
    "compress.cpp",
    "compr_multiarray.cpp",
    "compr_match_finder.cpp",
    "compr_leviathan.cpp",
    "compr_kraken.cpp",
    "compr_tans.cpp",
    "compr_entropy.cpp",
    "kraken.cpp",
]


def patch_match_finder(text: str) -> str:
    old_len = """    src = ExtractFromMlsInner(src, src_end, result, B);
    *result = t + (*result << A) + 256;"""
    new_len = """    src = ExtractFromMlsInner(src, src_end, result, B);
    if (!src)
      return NULL;
    *result = t + (*result << A) + 256;"""
    if old_len not in text:
        raise SystemExit("Expected ExtractLengthFromMls pattern not found in compr_match_finder.cpp.")
    text = text.replace(old_len, new_len, 1)

    old_off = """    src = ExtractFromMlsInner(src, src_end, result, B);
    *result = t + (*result << A) + 65536;"""
    new_off = """    src = ExtractFromMlsInner(src, src_end, result, B);
    if (!src)
      return NULL;
    *result = t + (*result << A) + 65536;"""
    if old_off not in text:
        raise SystemExit("Expected ExtractOffsetFromMls pattern not found in compr_match_finder.cpp.")
    text = text.replace(old_off, new_off, 1)

    old_lao = """void ExtractLaoFromMls(const MatchLenStorage *mls, int start, int src_size, LengthAndOffset *lao, int num_lao_per_offs) {
  for (; src_size--; start++) {
    int pos = mls->offset2pos[start];
    if (pos) {
      const uint8 *cur_ptr = &mls->byte_buffer[pos];
      LengthAndOffset *laocur = lao;
      for (int i = num_lao_per_offs; i--; laocur++) {
        cur_ptr = ExtractLengthFromMls(cur_ptr, cur_ptr + 32, &laocur->length, 1, 3);
        if (!cur_ptr)
          break;
        cur_ptr = ExtractOffsetFromMls(cur_ptr, cur_ptr + 32, &laocur->offset, 13, 7);
        if (!cur_ptr)
          break;
      }
    } else {
      lao->length = 0;
    }
    lao += num_lao_per_offs;
  }
}"""
    new_lao = """void ExtractLaoFromMls(const MatchLenStorage *mls, int start, int src_size, LengthAndOffset *lao, int num_lao_per_offs) {
  const int used = mls->byte_buffer_use;
  const uint8 *buffer = mls->byte_buffer.data();
  const bool valid_size = used > 0 && static_cast<size_t>(used) <= mls->byte_buffer.size();

  for (; src_size--; start++) {
    const int pos = mls->offset2pos[start];
    LengthAndOffset *entry = lao;
    LengthAndOffset *entry_end = lao + num_lao_per_offs;
    if (valid_size && pos > 0 && pos < used) {
      const uint8 *cur_ptr = buffer + pos;
      const uint8 *end = buffer + used;
      for (; entry != entry_end; ++entry) {
        LengthAndOffset match;
        cur_ptr = ExtractLengthFromMls(cur_ptr, end, &match.length, 1, 3);
        if (!cur_ptr || match.length == 0)
          break;
        cur_ptr = ExtractOffsetFromMls(cur_ptr, end, &match.offset, 13, 7);
        if (!cur_ptr)
          break;
        *entry = match;
      }
    }
    std::fill(entry, entry_end, LengthAndOffset{0, 0});
    lao = entry_end;
  }
}"""
    if old_lao not in text:
        raise SystemExit("Expected ExtractLaoFromMls pattern not found in compr_match_finder.cpp.")
    return text.replace(old_lao, new_lao, 1)


def main():
    require_native_inputs()
    expected_hashes = json.loads((KRAKEN / "SHA256SUMS.json").read_text(encoding="utf-8"))
    for name, expected in expected_hashes.items():
        actual = hashlib.sha256((KRAKEN / name).read_bytes()).hexdigest()
        if actual != expected:
            raise SystemExit(f"BLOCKED: vendored Kraken file checksum mismatch for {name}: expected {expected}, got {actual}.")
    out = Path(sys.argv[1])
    windows = "--windows" in sys.argv[2:]
    out.mkdir(parents=True, exist_ok=True)

    digests = {}
    for name in KRAKEN_HEADERS:
        content = (KRAKEN / name).read_text(encoding="utf-8")
        if name == "kraken.h":
            if sys.platform.startswith("linux"):
                apple_guard = '#ifdef __APPLE__\n#include <simde/x86/sse.h>\n#include <simde/x86/sse2.h>\n#endif'
                if apple_guard not in content:
                    raise SystemExit("The pinned SIMDe include guard was not found.")
                content = content.replace(
                    apple_guard,
                    '#if defined(__APPLE__) || (defined(__linux__) && defined(__aarch64__))\n#include <simde/x86/sse.h>\n#include <simde/x86/sse2.h>\n#elif defined(__linux__) && defined(__x86_64__)\n#include <emmintrin.h>\n#endif',
                    1,
                )
            content = (
                content.replace("Kraken_Decompress(", "WKRaw_Decompress(")
                .replace("Kraken_Compress(", "WKRaw_Compress(")
                .replace('visibility("default")', 'visibility("hidden")')
            )
            if windows:
                content = content.replace("#pragma once", "#pragma once\n#include <emmintrin.h>", 1)
                content = re.sub(r"static inline uint32_t _rotl\(uint32_t x, int n\) \{[^}]+\}", "", content, count=1)
                content = content.replace(
                    "#if defined(__GNUC__) || defined(__clang__)",
                    "#if defined(__forceinline)\n\t\t// Provided by the Windows toolchain.\n\t#elif defined(__GNUC__) || defined(__clang__)",
                    1,
                )
                content = content.replace("EXPORT int WKRaw_Decompress(", 'extern "C" int WKRaw_Decompress(', 1)
                content = content.replace("EXPORT int WKRaw_Compress(", 'extern "C" int WKRaw_Compress(', 1)
        (out / name).write_text(content, encoding="utf-8")
        digests[name] = hashlib.sha256(content.encode()).hexdigest()

    for name in KRAKEN_SOURCES:
        content = (KRAKEN / name).read_text(encoding="utf-8")
        if name == "compr_match_finder.cpp":
            content = patch_match_finder(content)
        elif name == "kraken.cpp":
            old_compress = """EXPORT int Kraken_Compress(uint8* src, size_t src_len, byte* dst, int level) {

    int outbytes = CompressBlock_Kraken(src, dst, src_len, level, 0, 0, 0);

    if (outbytes < 0) error("compress failed");

    return outbytes;
}"""
            new_compress = """EXPORT int WKRaw_Compress(uint8* src, size_t src_len, byte* dst, int level) {
    return CompressBlock_Kraken(src, dst, src_len, level, 0, 0, 0);
}"""
            if old_compress not in content:
                raise SystemExit("Expected Kraken_Compress body not found in kraken.cpp.")
            content = content.replace(old_compress, new_compress, 1)
            content = content.replace("Kraken_Decompress(", "WKRaw_Decompress(")
        (out / name).write_text(content, encoding="utf-8")
        digests[name] = hashlib.sha256(content.encode()).hexdigest()

    manifest = {
        "repository": "https://github.com/WolvenKit/kraken",
        "commit": KRAKEN_REVISION,
        "simde": SIMDE_REVISION,
        "changes": [
            "rename raw Kraken_Decompress/Kraken_Compress exports; hide internal symbols",
            "apply verified compr_match_finder.cpp MatchLenStorage bounds fix",
            "apply verified kraken.cpp return-error fix (return negative code instead of exit(1))",
        ],
        "sha256": digests,
    }
    if sys.platform.startswith("linux"):
        manifest["changes"].append("enable existing SIMDe headers on Linux ARM64")
    if windows:
        manifest["changes"].append("use Windows x64 SSE2 headers and toolchain intrinsics")
    (out / "source-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
