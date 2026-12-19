# Dependencies and provenance

WolvenKit Avalonia is a **standalone, self-contained repository** built on original [WolvenKit](https://github.com/WolvenKit/WolvenKit) components for Cyberpunk 2077 archive formats, CR2W parsing, Modkit pipelines, and App ViewModels. No external sibling checkouts are required to clone, build, or test this repository (`git clone && dotnet build` works directly).

This page identifies the internalized upstream revisions, vendored native sources, managed NuGet dependencies, and licensing/provenance records (see also [`LICENSE`](../LICENSE) and [`THIRD-PARTY-NOTICES.md`](../THIRD-PARTY-NOTICES.md)).

## Origin source provenance

| Input | Repository | Origin commit / revision | Location in this repository |
| --- | --- | --- | --- |
| Original WolvenKit (`Core`, `RED4`, `Common`, `Modkit`, `App`, lookup dictionaries, templates, icon) | [WolvenKit/WolvenKit](https://github.com/WolvenKit/WolvenKit) | `0ec593aa569ed90e91ea54e7abf353135740233b` (v10.0.0) | `src/WolvenKit.{Core,RED4,Common,Modkit,App}/`, `src/WolvenKit.Desktop/Assets/WolvenKit.ico` |
| Kraken decoder & compressor (19 C++/H files) | [WolvenKit/kraken](https://github.com/WolvenKit/kraken) | `f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1` | `native/third_party/kraken/` (SHA-256 verified via `SHA256SUMS.json`) |
| SIMDe (x86/SSE/SSE2 compatibility headers for ARM64) | [simd-everywhere/simde](https://github.com/simd-everywhere/simde) | `e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b` | `native/third_party/simde/` (includes `COPYING`) |
| Wwise Audio Tools (`ww2ogg` + `revorb` + static `libogg`/`libvorbis`) | [WolvenKit/wwise-audio-tools](https://github.com/WolvenKit/wwise-audio-tools) | `d02809ac264af49ff5ecf17d4beca278c2b16f71` (`libogg@06a5e026`, `libvorbis@84c02369`) | `native/third_party/wwtools/` (`LICENSE`, `LICENSE-ww2ogg`, `COPYING`) |

## How original WolvenKit code is integrated

| Area | What is internalized | How it is included | Reason |
| --- | --- | --- | --- |
| Archive parsing and CR2W | `src/WolvenKit.Core` and `src/WolvenKit.RED4` | First-class `<ProjectReference>` projects in `WolvenKit.Avalonia.slnx` | Preserve game-format parsing and generated RED4 types with zero external build steps |
| Common & lookup dictionaries | `src/WolvenKit.Common` (101/102 compiled files) + `Resources/*.kark`, `missinghashes.json` | Direct project sources and `<EmbeddedResource>` | Keep upstream hash/name, LUT, PhysX, TweakDB, LocKey, and EF Core SQLite behavior |
| Modkit pipelines & WScript | `src/WolvenKit.Modkit` (72/72 files) | Direct project sources with cross-platform `NVorbis`, `ClearScript.V8`, `OpusTools` | Full RED4 export/import/unbundle/pack/scripting parity |
| App ViewModels, Controllers & Tools | `src/WolvenKit.App` (382 compiled non-3D files) + `Resources/{launchprofiles.json,WolvenKitFileDefinitions.xml,TemplateFiles/**}` | Direct project sources | Complete non-3D ViewModel, Controller, Factory, Dialog, and 2D tab parity |
| Native ARM64 codec | Vendored Kraken C++ + SIMDe headers in `native/third_party/` | Patched at configure time by `native/prepare_decoder.py` and linked behind `native/boundary.cpp` | Offline ARM64 `libwkcodec` build with checked C ABI and SHA-256 input verification |
| Native x64 binaries | `src/WolvenKit.Core/lib/{kraken.dll,wwtools.dll,libkraken.so,libwwtools.so}` | Packaged strictly per-RID by `WolvenKit.Desktop.csproj` (`win-x64` / `linux-x64` only) | Never leaked into macOS/Linux ARM64 bundles (enforced by `scripts/verify.py`) |

The embedded lookup dictionaries in `src/WolvenKit.Common/Resources/` are:

```text
basecruids.kark
usedhashes.kark
noderefs.kark
tweakdbstr.kark
missinghashes.json
```

### Not included in the current runtime

The original **WPF application shell**, Windows-only `DirectXTexNet`/`NAudio`/`Syncfusion`/`HelixToolkit.SharpDX`, and Phase 4 3D preview (`RDTMeshViewModel` + 3D models) are excluded. `WolvenKit.Modkit` is at 72/72 parity using `Microsoft.ClearScript.V8` (`7.4.5`, MIT, with per-RID native packages in `WolvenKit.Desktop.csproj`) and pure managed `NVorbis` (`0.10.5`, MIT). `WolvenKit.Common` is at 101/102 compiled parity using `Microsoft.EntityFrameworkCore.Sqlite` (`9.0.2`, MIT), `System.Numerics.Vector3` for PhysX `GeometryCacheService`, and `SkiaSharp` + `BCnEncoder.Net` for `RedImage` / `RedImage.Lut`.

## Generated sources and build artifacts

### Native decoder

[`native/prepare_decoder.py`](../native/prepare_decoder.py) verifies SHA-256 digests against `native/third_party/kraken/SHA256SUMS.json`, applies the verified ASan bounds and error-return patches into CMake's build directory, and [`native/CMakeLists.txt`](../native/CMakeLists.txt) builds `libwkcodec` with [`native/boundary.cpp`](../native/boundary.cpp) and [`native/boundary.h`](../native/boundary.h). Generated native outputs stay in ignored `artifacts/` build directories.

## Managed and desktop packages

Direct managed dependencies are declared in the `.csproj` files, not in this document. The Desktop project currently uses **Avalonia 12.1.6**; other packages depend on their owning project.

Start with:

- [`WolvenKit.Desktop.csproj`](../src/WolvenKit.Desktop/WolvenKit.Desktop.csproj) — Avalonia UI, docking, and platform packages.
- [`WolvenKit.App.csproj`](../src/WolvenKit.App/WolvenKit.App.csproj) — application ViewModels, controllers, and services.
- [`WolvenKit.Modkit.csproj`](../src/WolvenKit.Modkit/WolvenKit.Modkit.csproj) — Modkit pipelines, `NVorbis`, and ClearScript V8.
- [`WolvenKit.Tests.csproj`](../tests/WolvenKit.Tests/WolvenKit.Tests.csproj) — xUnit test framework and test fixtures.

The restore output (`project.assets.json`) shows the resolved transitive graph. The staged `.deps.json` files describe runtime dependencies for produced binaries. Neither should be added to Git as a substitute for declaring direct package versions.

The currently documented .NET SDK selection is in [`global.json`](../global.json). The macOS setup page covers the SDK, NuGet sources and caches in more detail.

### Offline packages and private feeds

The build may use configured NuGet sources, a fully populated local cache or a local package folder. Do not commit API keys, credentials or full paths to private package feeds. Verify that the source actually contains the needed package versions before describing a build as offline-reproducible.

## Platform-specific runtime inputs

| Target | Native library packaging |
| --- | --- |
| macOS ARM64 | Builds `libwkcodec.dylib` and `libwwtools.dylib` from `native/CMakeLists.txt` (verified ARM64-only via `scripts/verify.py`) |
| Linux ARM64 | Builds `libwkcodec.so` and `libwwtools.so` from `native/CMakeLists.txt` |
| Windows x64 | Uses `oo2ext_7_win64.dll` via `Oodle.Load` + packages upstream `kraken.dll` and `wwtools.dll` |
| Linux x64 | Packages upstream `libkraken.so` and `libwwtools.so` |

## Licensing, copyright and redistribution

See root [`LICENSE`](../LICENSE) (GPL-3.0) and [`THIRD-PARTY-NOTICES.md`](../THIRD-PARTY-NOTICES.md) for the complete provenance table covering internalized WolvenKit sources, Kraken, SIMDe, `wwise-audio-tools`/`ww2ogg`/`revorb`, `libogg`, `libvorbis`, and managed NuGet dependencies. Original Cyberpunk 2077 game archives and assets stay strictly local and are never committed to this repository.

## Updating a dependency

Dependency changes are not routine patch bumps. Propose and review them as changes to parser behavior and build provenance:

1. Explain **why** the new upstream revision or package version is needed.
2. Identify the exact new revision and any source/ABI/resource changes.
3. Update and verify the pin definitions/checks; include submodule revisions where relevant.
4. Regenerate managed/native derived code in a clean output directory.
5. Run a fresh macOS build, native boundary tests and available managed/real-input regression tests.
6. Compare serialized project metadata, hash behavior, representative CR2W reads, decoder output and protected file fingerprints.
7. Reassess license/notice requirements and document any change in support or behavior.

Use the [Development workflow](development/workflow.md) for runnable commands. If real game or corpus inputs are unavailable, record the affected checks as blocked rather than silently dropping them.
