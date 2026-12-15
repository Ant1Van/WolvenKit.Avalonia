# Dependencies and provenance

WolvenKit Avalonia intentionally reuses selected original WolvenKit components rather than maintaining independent implementations of Cyberpunk 2077 archive formats, CR2W parsing and resource metadata. The consequence is that the source tree in this repository is **not sufficient on its own**: pinned sibling checkouts and a compatible build toolchain are required.

This page identifies those inputs, how they enter the build and what remains to be verified before source or binary redistribution.

## Pinned source revisions

| Input | Repository | Commit / revision | Expected location relative to this repository |
| --- | --- | --- | --- |
| Original WolvenKit | [WolvenKit/WolvenKit](https://github.com/WolvenKit/WolvenKit) | `8597a211b1d19d25a667489185843fffccd26322` | `../upstream` |
| Kraken source candidate | [WolvenKit/kraken](https://github.com/WolvenKit/kraken) | `f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1` | `../native-audit/candidate-A` |
| SIMDe | Submodule of the pinned Kraken checkout | `e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b` | `../native-audit/candidate-A/simde` |

These are **source provenance pins**, not a claim that the current sources are packaged or safe to redistribute. They are exact references, not tags such as `latest` or `main`.

### Example sibling checkout setup

From a new parent `workspace/` directory, after cloning or copying the WolvenKit Avalonia repository into `WolvenKit.Avalonia/`:

```sh
git clone https://github.com/WolvenKit/WolvenKit.git upstream
git -C upstream checkout 8597a211b1d19d25a667489185843fffccd26322

mkdir -p native-audit
git clone https://github.com/WolvenKit/kraken.git native-audit/candidate-A
git -C native-audit/candidate-A checkout f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1
git -C native-audit/candidate-A submodule update --init --recursive
```

A pinned revision can only be checked out if it is available from the named remote. Do not replace a missing commit with the latest branch to force the build. If the SIMDe submodule does not resolve to the expected revision, stop and investigate instead of silently building against another version.

Confirm the exact state:

```sh
git -C upstream rev-parse HEAD
git -C native-audit/candidate-A rev-parse HEAD
git -C native-audit/candidate-A/simde rev-parse HEAD

git -C upstream status --short
git -C native-audit/candidate-A status --short
```

The expected hashes are listed in the table above. A nonempty status requires review; a clean tracked tree is part of the established build/evidence workflow.

The maintained build scripts provide dependency checks (see [`scripts/dependencies.py`](../scripts/dependencies.py)). Prefer their verified preflight behavior over ad hoc file copying. If a fresh checkout cannot reproduce these steps, that is a project issue to fix—not something the contributor should conceal by modifying upstream.

## How original WolvenKit code is reused

| Area | What is reused | How it is included | Reason |
| --- | --- | --- | --- |
| Archive parsing and CR2W | Original `WolvenKit.Core` and `WolvenKit.RED4` | Original project files built to separate local output | Preserve game-format parsing and generated RED types |
| Name/hash resolution | `HashService.cs`, `SAsciiString.cs`, embedded lookup resources | Linked source and resources | Keep upstream hash/name behavior |
| Virtual directory representation | `RedFileSystemModel.cs` | Linked source | Reuse original directory semantics |
| Project XML | `CP77Mod.cs` | Linked unchanged source | Preserve existing `.cpmodproj` format |
| Project model | Original `Cp77Project.cs` and `ProjectManager` | Portable subset of `WolvenKit.App` | Own the active project, project archive, and project save lifecycle |
| Property information | RED4 reflection/type APIs | Referenced assembly | Preserve RED types, ordinals and source metadata |
| Display-path composition | Adapted logic from original `ChunkViewModel.XPath` | Small project-owned contract function | Preserve display-path behavior without importing the large WPF ViewModel |
| Native decompression | Pinned Kraken-derived decoder-only source | Generated source compiled with project-owned C++ boundary | Provide the ARM64 decoder path behind a checked native interface |

The linked lookup resources used by the adapters include:

```text
usedhashes.kark
noderefs.kark
tweakdbstr.kark
missinghashes.json
```

Their filenames are listed here to make the build's data inputs transparent. Their original provenance and redistribution permissions must be reviewed separately from the source code that reads them.

### Not reused as part of the current runtime

The original **WPF application shell** and its full ViewModels are not compiled into the Avalonia frontend. The original **Common assembly** is also not a runtime dependency merely because selected source files retain `WolvenKit.Common.*` namespaces.

The workbench does not yet reimplement the original 3D viewers (Phase 4), app-level WScript editor/audio player UI, or platform-specific WPF services. `WolvenKit.Modkit` is at 72/72 upstream file parity using `Microsoft.ClearScript.V8` (`7.4.5`, MIT, with per-RID `Microsoft.ClearScript.V8.Native.*` packages in `WolvenKit.Desktop.csproj`) and pure managed `NVorbis` (`0.10.5`, MIT) in place of `NAudio`. `WolvenKit.Common` is at 101/102 compiled upstream file parity (excluding only Windows-only `TexHelperExtensions.cs` for `DirectXTexNet`) using `Microsoft.EntityFrameworkCore.Sqlite` (`9.0.2`, MIT) for `RedDBContext`, `System.Numerics.Vector3` for PhysX `GeometryCacheService`, and `SkiaSharp` + `BCnEncoder.Net` for `RedImage` / `RedImage.Lut`.

## Generated sources and build artifacts

The build uses generated files, but those files are **not canonical source files to edit by hand**.

### Original project model

The desktop project lifecycle now uses the full pinned `Cp77Project` and original `ProjectManager`. The retired [metadata extraction script](../scripts/prepare_reuse.py) remains available for earlier validation and is no longer invoked by the build. [Source provenance](architecture/reader-in-process.md)

### Native decoder

[`native/prepare_decoder.py`](../native/prepare_decoder.py) derives decoder-only C++ from the pinned Kraken candidate and related helpers. [`native/CMakeLists.txt`](../native/CMakeLists.txt) builds that material with the project-owned boundary implementation.

The current boundary code lives in [`native/boundary.cpp`](../native/boundary.cpp) and [`native/boundary.h`](../native/boundary.h). Its purpose includes checked input/output sizes, guarded/padded buffers and a controlled C ABI. **A boundary is not a license grant or proof of complete memory safety.**

Generated decoder code, local binary output, symbols and packaged application files belong in ignored build directories. Pin verification must run before using generated output so an old binary cannot silently appear to match a new source checkout.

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
