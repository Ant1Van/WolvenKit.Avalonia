# Dependencies and provenance

WolvenKit Avalonia is a **standalone, self-contained repository** built on original [WolvenKit](https://github.com/WolvenKit/WolvenKit) components for Cyberpunk 2077 archive formats, CR2W parsing, Modkit pipelines, and App ViewModels. No external sibling checkouts are required to clone, build, or test this repository (`git clone && dotnet build` works directly).

This page identifies the internalized upstream revisions, vendored native sources, managed NuGet dependencies, and licensing/provenance records (see also [`LICENSE`](../LICENSE) and [`THIRD-PARTY-NOTICES.md`](../THIRD-PARTY-NOTICES.md)).

## Origin source provenance

| Input | Repository | Origin commit / revision | Location in this repository |
| --- | --- | --- | --- |
| Original WolvenKit (`Core`, `RED4`, `Common`, `Modkit`, `App`, lookup dictionaries, templates, icon) | [WolvenKit/WolvenKit](https://github.com/WolvenKit/WolvenKit) | `8597a211b1d19d25a667489185843fffccd26322` | `src/WolvenKit.{Core,RED4,Common,Modkit,App}/`, `src/WolvenKit.Desktop/Assets/WolvenKit.ico` |
| Kraken decoder & compressor (19 C++/H files) | [WolvenKit/kraken](https://github.com/WolvenKit/kraken) | `f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1` | `native/third_party/kraken/` (SHA-256 verified via `SHA256SUMS.json`) |
| SIMDe (x86/SSE/SSE2 compatibility headers for ARM64) | [simd-everywhere/simde](https://github.com/simd-everywhere/simde) | `e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b` | `native/third_party/simde/` (includes `COPYING`) |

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

- [`WolvenKit.Desktop.csproj`](../src/WolvenKit.Desktop/WolvenKit.Desktop.csproj) — Avalonia UI and platform packages.
- [`WolvenKit.Adapters.csproj`](../src/WolvenKit.Adapters/WolvenKit.Adapters.csproj) — archive/metadata integration.
- [`WolvenKit.Presentation.csproj`](../src/WolvenKit.Presentation/WolvenKit.Presentation.csproj) — view-model dependencies.
- [`WolvenKit.Tests.csproj`](../tests/WolvenKit.Tests/WolvenKit.Tests.csproj) — test frameworks and related libraries.

The restore output (`project.assets.json`) shows the resolved transitive graph. The staged `.deps.json` files describe runtime dependencies for produced binaries. Neither should be added to Git as a substitute for declaring direct package versions.

The currently documented .NET SDK selection is in [`global.json`](../global.json). The macOS setup page covers the SDK, NuGet sources and caches in more detail.

### Offline packages and private feeds

The build may use configured NuGet sources, a fully populated local cache or a local package folder. Do not commit API keys, credentials or full paths to private package feeds. Verify that the source actually contains the needed package versions before describing a build as offline-reproducible.

## Platform-specific runtime inputs

| Target | Current native/runtime situation |
| --- | --- |
| macOS ARM64 | Verified Desktop Reader with native decoder. Historical Worker fixtures use `sandbox-exec`. |
| Ubuntu 26.04 ARM64 | Linux ARM64 Kraken ELF and the Bubblewrap worker have been exercised with the original managed reader. See the [worker guide](architecture/worker-architecture-history.md) for the tested system libraries |
| Windows x64 | The Standard AppContainer prototype exercised pinned Core/RED4 with uncompressed synthetic data on physical Windows 10 x64. The production file source and bounded Windows native decoder remain unverified |

A successful managed cross-compile is **not** equivalent to a successful sandboxed native runtime. See [Roadmap](roadmap.md).

## Licensing, copyright and redistribution review

**No final redistribution grant for the assembled workbench is documented here.** There are distinct source/code/data components whose obligations must be assessed:

1. **Original WolvenKit** — the upstream repository contains GPLv3 text; Core and RED4 package metadata have been observed declaring MIT. Those facts must be reconciled with actual file-level grants and any exceptions instead of assuming a single blanket license.
2. **Linked/adapted upstream source** — selected Common/App files, metadata fragments, path behavior and embedded lookup dictionaries need an inventory of original copyright, modifications and applicable terms.
3. **Kraken-derived decoder** — the inspected decoder carries a GPLv3-or-later notice. Generation changes the compilation unit; the exact source fragments, headers and helper implementations must be checked. Some nearby compressor-oriented source files have separately reported restrictions and must not be treated as automatically redistributable.
4. **SIMDe** — applicable permissive notices and copyright text must be preserved for actually used headers.
5. **NuGet and native runtime assets** — check direct/transitive dependencies and any bundled runtime binaries for their own terms.
6. **Game data** — original Cyberpunk 2077 archives and resource examples stay local unless there is explicit permission for redistribution.

A technical process boundary (IPC, worker or sandbox) does **not** itself determine license obligations. Before a public source or binary release, produce a verified inventory identifying source path, pinned revision, notice holder, relevant license and whether the item is embedded, linked, generated or shipped. Decide the project's own license only after that analysis.

Do not publish an apparently convenient root `LICENSE` or `NOTICE` without checking what it accurately covers. A future third-party notice index can explain the actual scope once reviewed.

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
