# WolvenKit Avalonia

**An experimental, cross-platform-oriented desktop workbench for Cyberpunk 2077 modding, built with Avalonia and the original WolvenKit libraries.**

WolvenKit Avalonia is an independent work-in-progress frontend and application layer around reusable parts of [WolvenKit](https://github.com/WolvenKit/WolvenKit). Its long-term direction is to make more of the WolvenKit workflow available beyond the original WPF application. **It is not a complete port of WolvenKit today.**

The currently demonstrated application can browse local game archives, inspect parsed CR2W resources and manage the metadata of WolvenKit projects. It deliberately prioritizes working functionality, reuse of upstream code and process isolation over reproducing the original interface.

> **Development status:** Experimental. The desktop has been validated on **macOS ARM64**. A headless sandboxed worker has been tested on **Ubuntu 26.04 ARM64**. The Windows x64 Standard AppContainer diagnostic prototype was validated on physical Windows 10. The production launcher remains fail-closed. See the [worker build and validation guide](docs/building/worker-platforms.md) for the scope of each result.

## Relationship to the original WolvenKit

This project builds on work by the original WolvenKit developers and the Cyberpunk 2077 modding community. It directly builds the original Core/RED4 projects and reuses selected source components, metadata contracts, resources and navigation behavior. It does **not** bundle or port the original WPF desktop application.

The source revisions currently used for development are pinned and documented in [Dependencies and provenance](docs/dependencies.md). Upstream code remains a separate checkout; local changes to this workbench should not silently patch the original WolvenKit tree.

The repository and any eventual distribution of binaries require a separate review of the applicable licenses and attribution. **The existence of source code here is not a claim that every dependency can be redistributed under one license.**

## Current capabilities

| Area | Available now | Important boundary |
| --- | --- | --- |
| Archive browsing | Connect up to eight local `.archive` files and browse virtual folders | Each archive retains its own identity; there is no automatic mod-precedence resolution |
| Resource discovery | Search by name, depot path, hash or extension, with paginated results | The advanced query language of the original WolvenKit is not yet implemented |
| CR2W inspection | Open multiple read-only documents and examine typed property trees | Views are bounded snapshots, not complete writable object graphs |
| Resource metadata | Inspect RED types, property paths, reference/dependency information and buffer headers | Some references are empty; an empty reference slot is not a resolved dependency |
| Workspace operations | Switch archives and documents, cancel reads and close documents | Resource reads run through a worker on the currently validated macOS backend |
| Project metadata | Create/open `.cpmodproj` files, browse project directories and explicitly save project metadata | Project metadata can be written; **game resources cannot** |

The workbench uses the original WolvenKit CR2W reader, resource types, reflection facilities and hashing/name-resolution components where appropriate. See [Architecture](docs/architecture/overview.md) for the separation between upstream code and project-owned adapters.

### Not implemented

The following features should **not** be inferred from the ability to open or inspect a resource:

- Editing and safely saving CR2W game resources.
- Importing, exporting, packing, installing or publishing mods.
- 3D, texture, material, graph or other full editor views.
- The full original asset-browser search syntax, file watchers and project resource workflows.
- Dockable workspaces, full UI/UX parity, undo/redo or complete WPF ViewModel migration.
- A verified Linux or Windows desktop.

These are possible future areas, not release promises. The [Roadmap](docs/roadmap.md) distinguishes current work from investigation and longer-term goals.

## Supported and planned environments

| Environment | Status | Notes |
| --- | --- | --- |
| Apple Silicon / macOS ARM64 | **Validated development target** | .NET 10, Avalonia 12.1.6, native decoder and a sandboxed worker |
| Ubuntu 26.04 ARM64 | **Headless worker validated** | Bubblewrap isolation, native Kraken and real Core/RED4 reads |
| Windows x64 | **W3 diagnostic prototype completed** | Standard AppContainer verified on Windows 10 x64 with synthetic inputs. Production archive reads fail closed. Native decoding remains pending |
| Other operating systems and architectures | **Not tested** | A portable .NET codebase alone does not establish runtime compatibility |

The current macOS developer bundle declares **macOS 27.0** as its minimum. This records the bundle configuration and validation environment; it is **not** evidence that earlier macOS releases were tested.

## Quick start: macOS ARM64

This project is currently built **from source**. It is not distributed as a signed, packaged end-user release.

### 1. Prepare the tools

You need an Apple Silicon Mac, an ARM64 .NET 10 SDK matching [`global.json`](global.json), Python 3.11+, Git, Apple Clang, CMake 3.20+ and Ninja. `sandbox-exec` must be available for archive-reading operations. NuGet packages must be available from configured feeds or an existing package cache.

Check your environment:

```sh
dotnet --info
python3 --version
cmake --version
ninja --version
xcrun --find clang
test -x /usr/bin/sandbox-exec && echo 'sandbox-exec available'
```

### 2. Obtain the source dependencies

Place the application checkout alongside pinned WolvenKit and Kraken checkouts:

```text
workspace/
├── WolvenKit.Avalonia/       # This repository
├── upstream/                # Original WolvenKit at the pinned revision
└── native-audit/
    └── candidate-A/         # Pinned Kraken source
        └── simde/           # Pinned SIMDe submodule
```

The exact revisions, acquisition example and validation commands are in [Build on macOS ARM64](docs/building/macos-arm64.md). These sibling directories are **build inputs**, not source files that should be copied into this repository.

### 3. Build and run

From the `WolvenKit.Avalonia/` directory:

```sh
python3 scripts/wolvenkit.py build
python3 scripts/wolvenkit.py verify
python3 scripts/wolvenkit.py run
```

The developer app is staged at:

```text
artifacts/phase2/macos-arm64/WolvenKit.app
```

The current directory name reflects an earlier development phase; it is not the product name. The bundle is unsigned and framework-dependent, so a compatible installed .NET runtime is required.

**An installed copy of Cyberpunk 2077 is not required for the ordinary source build or to open an empty workspace.** Actual game archives are needed when you want to inspect game content, and additional local inputs are needed for the full regression suite.

For setup steps, offline package configuration and troubleshooting, use the [macOS build guide](docs/building/macos-arm64.md).

## Using the workbench

1. Run the app with the command above. The initial workspace can be empty.
2. Use **Add Archive…** (or **Cmd+O**) to choose a local `.archive`, or provide an archive path to the runner:

   ```sh
   python3 scripts/wolvenkit.py run "/absolute/path/to/example.archive"
   ```

3. Browse folders or search for a resource by its name, depot path or hash. Some folders and result sets are paginated rather than fully loaded at once.
4. Open a resource to inspect its **Properties**, **Dependencies** and **Buffers**. Property search operates on the currently loaded, bounded document snapshot.
5. To manage a project, create or open a `.cpmodproj` and explicitly save **project metadata**. Choose a project location outside game-installation and source-checkout directories.
6. Use **Cancel** or **Escape** to stop an active read. Closing archives/documents releases their associated workbench state.

Game archives and CR2W resources remain read-only. A project metadata save is **not** a resource edit or mod-build operation.

## Safety and resource boundaries

The current macOS archive/CR2W path runs in a dedicated worker process using a restricted `sandbox-exec` policy. Resource access, IPC frames, parsing output and caches have explicit size and time limits. The native decoder is not loaded into the Avalonia GUI process.

These controls reduce the impact of failures; they do **not** prove immunity to malformed input, native bugs or sandbox escapes. The application may reject legitimate large resources when they exceed configured limits. Read the [Architecture](docs/architecture/overview.md) for the actual process boundary, limits and known gaps.

Do not use test fixtures that write to a real game installation. Keep local archives, generated binaries, logs and historical regression evidence out of source control.

## Development and contributions

The repository contains project-owned C#, C++, Python, CMake and AXAML source, tests, and build tooling. Start here:

- [Contributing](CONTRIBUTING.md) — workflow, coding conventions, review expectations and safe test practices.
- [Development workflow](docs/development/workflow.md) — build/test commands, real-input regression, artifacts and troubleshooting.
- [Architecture](docs/architecture/overview.md) — modules, worker IPC, native decoder and security model.
- [Dependencies and provenance](docs/dependencies.md) — source pins, generated code and third-party review requirements.
- [Roadmap](docs/roadmap.md) — development priorities and status without deadlines.

This is an evolving engineering project. When reporting a problem, include your operating system/architecture, command, sanitized error output and the smallest reproducible example that does not expose private game content or secrets.

## Project status and credits

WolvenKit Avalonia is a separate experimental effort building on [WolvenKit](https://github.com/WolvenKit/WolvenKit). Credit for upstream APIs, tools and game-format research belongs to their original authors and contributors. Any future upstream integration or first-party release would require an explicit decision by the relevant maintainers; neither is guaranteed by this repository.

A complete redistribution license and notices inventory is **still under review**. See [Dependencies and provenance](docs/dependencies.md) before reusing, repackaging or distributing source and native binaries.
