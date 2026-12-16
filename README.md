# WolvenKit Avalonia

**A cross-platform Avalonia port of the original WolvenKit desktop application for Cyberpunk 2077 modding (Windows, macOS, Linux).**

WolvenKit Avalonia ports the pinned [WolvenKit](https://github.com/WolvenKit/WolvenKit) (`8597a211b1d19d25a667489185843fffccd26322`) in-process architecture to Avalonia (.NET 10, Avalonia 12.1.6), directly reusing original upstream `Core`, `RED4`, `Common`, `Modkit`, and `App` implementations wherever technically possible.

The Desktop application runs original `GenericHost`, `AppArchiveManager`, `HashServiceExt`, `ProjectManager`, `Red4ParserService`, `CR2WReader`, `RedDocumentViewModel`, `Oodle`/`KrakenNative` compression, and WolvenKit Resources 2.3.0 dependency lookups directly in-process.

> **Development status:** Active port. The in-process Desktop application (Asset Browser, CR2W reader/editor/writer, New File catalog, CR2W ↔ JSON conversion, A05 WolvenKit Resources 2.3.0, Project Workspace & Explorer, Pack/Install Mod) has been runtime-verified on **macOS ARM64**, **Ubuntu 26.04 ARM64**, and **Windows x64**. See [Architecture](docs/architecture/overview.md) and [Roadmap](docs/roadmap.md).

## Relationship to the original WolvenKit

This project builds on work by the original WolvenKit developers and the Cyberpunk 2077 modding community. It directly builds the pinned upstream `WolvenKit.Core` and `WolvenKit.RED4` assemblies and reuses upstream services, document models, archive management, and navigation behavior, adapting only the WPF presentation layer to Avalonia and adding minimal OS-specific compatibility shims.

The source revisions currently used for development are pinned and documented in [Dependencies and provenance](docs/dependencies.md). Upstream code remains a separate read-only checkout; local changes to this repository do not patch the upstream tree.

## Current capabilities

| Area | Available now | Notes |
| --- | --- | --- |
| Asset Browser | Browse full game and mod installations (`Game`, `Mods`, `All Sources`) or individual `.archive` files; multi-select `Add to Mod` | Backed directly by upstream `AppArchiveManager` and `SourceCache` |
| Resource search | Search by name, depot path, hash, extension, and `using:` / `used_by:` dependency queries | Dependency queries use installed WolvenKit Resources 2.3.0 SQLite |
| CR2W editing & saving | Open archive files (read-only) and project files (editable), edit primitives/enums/bitfields/refs/colors/vectors/quaternions/euler angles/world positions/`CVariant`/handles/polymorphic arrays/dynamic properties/buffers/`EmbeddedFiles`, `Save` (`Cmd/Ctrl+S`), `Save As…`, `Save All`, unsaved-changes guard | Uses upstream `Red4ParserService`, `CR2WReader`, `CR2WWriter`, `RedDocumentViewModel`, and `ChunkViewModel` |
| New File catalog | Upstream `New File…` dialog with **CR2W Files** (all 80+ RED4 types from `FileTypeHelper`), **TweakDB** (`.yaml`), **ArchiveXL** (`.archive.xl`), and **Scripts** (`.reds`, `.lua`) | Driven directly by upstream `WolvenKitFileDefinitions.xml`; auto-opens created CR2W files in the editor and non-CR2W files in the OS default app |
| CR2W ↔ JSON | Convert project CR2W files to/from WolvenKit JSON (`RedJsonSerializer` + `RedFileDto`) and copy/paste chunks as JSON | Uses upstream JSON serializer directly |
| Pack & Install Mod | `Pack Mod` (`source/archive` → `packed/archive/pc/mod/<mod>.archive` + `source/resources/**` → `packed/`), `Install Mod` (with macOS `archive/Mac/mod` mapping), `Open Packed` | Uses upstream `ArchiveWriter` + in-process `Oodle.Compress` / `Kraken_Compress` |
| WolvenKit Resources (A05) | Download or import official Resources 2.3.0 (`.zip`/`.kark`/`.db`), run **Find used files** / **Find files using this** | Uses `Oodle.Decompress` (`oo2ext_7_win64.dll` / `kraken.dll`) on Windows x64 and `libwkcodec` on ARM64 |
| Project Workspace (A06–A08) | Create/open `.cpmodproj`, browse project tree, create folders/files, copy, rename/move, delete to system Trash / Recycle Bin, project settings, open non-CR2W files in OS default app | Native backends for macOS (APFS + Trash), Windows (NTFS + Recycle Bin), and Linux (ext4 + XDG Trash) |
| Common (101/102 compiled parity) | Complete cross-platform `WolvenKit.Common` (`101/102` compiled upstream files; only `TexHelperExtensions.cs` for Windows-only `DirectXTexNet` excluded, while upstream itself excludes `RED3/**`): 3D LUT `.cube` & Hald PNG (`RedImage.Lut`), PhysX `BV4TriangleMesh`/`ConvexMesh` & `GeometryCacheService` (via `System.Numerics.Vector3` without `SharpDX`), `inkWidgetSerializer`, `RedDBContext` (`Microsoft.EntityFrameworkCore.Sqlite`), `PercentProgressService`, `ObjectDumper`, and all RED4/DDS/JSON/Hash/Tweak/LocKey services | Verified on macOS ARM64 with real Steam `03_night_city.geometry_cache` PhysX buffers and 3D LUT `.xbm` → `.cube`/Hald PNG (cross-publish verified on Windows/Linux) |
| Modkit (72/72 parity), Import/Export & `RedImage` | Complete upstream `WolvenKit.Modkit` (72/72 files: `ModTools : IModTools`, `Export`, `Import`, `Unbundle`, `Pack`, `Rebuild`, `RedConverter`, `RED4/Tasks/*` `IConsoleFunctions`, `Scripting/*` V8 `ScriptService` + `ScriptFunctions`, `OpusTools`/`OpusInfo`, `.mesh`/`.anims`/`.morphtarget`/`.rig`/`.ent`/`.mlmask`/`.inkatlas` ↔ glTF/GLB & PNG/TGA/DDS, `.wem` → `.ogg`/`.wav`/`.mp3`) plus batch **Export Tool** & **Import Tool** with per-file `ExportArgs`/`ImportArgs` editor | Cross-platform `RedImage` (`BCnEncoder.Net` + `SkiaSharp` + 32-bit TGA), `Microsoft.ClearScript.V8` (platform-conditional native V8 per OS/arch), pure managed `NVorbis` `.ogg`→`.wav`, cross-platform `OpusTools`/`OpusInfo` (`opusenc`/`opusdec`/`ffmpeg`), and upstream `wwtools` packaged for Windows x64 (`wwtools.dll`) & Linux x64 (`libwwtools.so`) |
| Texture Preview & `inkTextureAtlas` | Live **Texture Preview** tab for `.xbm`, `.cubemap`, `.texarray`, `.envprobe` (with PNG export and in-place `.xbm` texture replacement) and **Part Mapping** tab for `.inkatlas` (slot selector, cropped part thumbnails, Redscript snippet copy, PNG export) | Backed by `RDTTextureViewModel` and `RDTInkTextureAtlasViewModel` over cross-platform `RedImage` + `SkiaSharp` |
| Graph Editor (`.questphase`, `.scene`, `.behavior`) | Full upstream `RedGraph` engine (130+ files: Quest/Scene/Behavior node wrappers, MSAGL auto-layout, `NodeWrapperFactory`, `TimelineService`, `RedTypeTemplateService`, `GraphClipboardManager`) + interactive Avalonia 2D node/edge editor (pan/zoom, add/duplicate/delete nodes, drag-to-connect & disconnect sockets, comments, right-click menu) | Verified on macOS ARM64 with real Steam `.questphase`, `.scene`, and `.behavior` files (cross-publish verified on Windows/Linux) |
| WScript & Script Manager | Upstream `AppScriptService` (`wkit.*` full `AppScriptFunctions` API, `onSave`/`onExport`/`onPreImport`/`onImportFromJson`/`onParsingError` hooks via `AppHookService`, `ui.AddMenuItem` + `IScriptableControl`), `ScriptManagerViewModel`, `WScriptDocumentViewModel`, and Avalonia **Scripts** tab (create, edit, save, run, stop, reload UI scripts) | Runs natively on V8 (`Microsoft.ClearScript.V8`) across macOS ARM64, Windows x64, Linux x64/ARM64 |
| App-level ViewModels, Controllers, Factories & 2D Tabs (`WolvenKit.App`) | Complete non-3D `WolvenKit.App` parity (**382** compiled files: **288** linked directly from `upstream/` + **94** cross-platform ports, zero `WOLVENKIT_WPF`/`HelixToolkit`/`System.Drawing` dependencies): full `AppViewModel` (`ComplexFiles` + `WScript` + modal/overlay lifecycle), `MenuBarViewModel`, `RibbonViewModel`, `StatusBarViewModel`, `HomePageViewModel`, `WelcomePageViewModel`, `PluginsToolViewModel`, `PluginService` (`Octokit`), `RED4Controller` (macOS `archive/Mac/mod` & `archive/Mac/hot` aware), `AssetBrowserViewModel`, `ProjectExplorerViewModel` + `Watcher`, `PropertiesViewModel` (metadata + 2D preview + Phase 4 3D slot), `RedDocumentViewToolbarModel`, `SectionTimelineViewModel`, 2D document tabs (`RDTLayeredPreviewViewModel` for `.mlmask`/`.texarray`/`.envprobe`, `RDTWidgetViewModel` for `.inkwidget` + XML export), full 40-command `ChunkViewModel`, `Interactions` (30/30 delegates + desktop hooks), all Factories (`Page`/`Dialog`/`Pane`/`Document`/`DocumentTab`/`Chunk`), and all non-Windows Dialog ViewModels | Wired in `GenericHost` DI and verified by 220 automated tests (cross-publish verified on Windows/Linux) |
| Upstream Tool Panels | **Tweak Browser** (`tweakdb.bin` / `tweakdb_ep1.bin` + TweakXL YAML export), **LocKey Browser**, **Log** (live Serilog sink with level/text filtering), and **Settings** dialog | Backed by upstream `ToolViewModel`, `TweakXL`, `TweakBrowserViewModel`, `LocKeyBrowserViewModel`, `LogViewModel`, and `SettingsManager` |
| Native codec | In-process `Kraken_Decompress` and `Kraken_Compress` + `CR2WWriter` / `ArchiveWriter` round-trip verified | `libwkcodec.dylib` (macOS ARM64), `libwkcodec.so` (Linux ARM64), `oo2ext_7_win64.dll` / `kraken.dll` (Windows x64), `libkraken.so` (Linux x64) |

### Not yet implemented

- **Avalonia UI 1:1 parity & dockable shell** (replacing the current split workbench layout with an upstream-style dockable multi-pane UI, themes, file-type icons, and UI surfaces for the ported tools & dialogs).
- **Native macOS ARM64 `libwwtools.dylib`** for `.wem` → `.ogg`/`.wav` decoding on macOS (upstream `WolvenKit.Core` bundles `wwtools.dll` for Windows x64 and `libwwtools.so` for Linux x64; `NVorbis` OGG → WAV and `OpusTools` `.opusinfo` export work on all platforms).
- **3D mesh/entity/world viewers** (Phase 4: shared REDengine scene prep layer + platform backends — DX11 on Windows, Metal on macOS, Vulkan candidate on Linux).

## Platform validation matrix

| Environment | Build / Publish | Desktop Runtime | Native Codec |
| --- | --- | --- | --- |
| macOS ARM64 (Apple Silicon) | **PASS** | **Owner-verified** (Asset Browser, CR2W editing/saving, New File, JSON, Pack/Install, A05, A07–A08) | `libwkcodec.dylib` (`Kraken_Compress` + `Kraken_Decompress` + `WK_ResourcesDecompress`) |
| Ubuntu 26.04 ARM64 | **PASS** | **Owner-verified** (Asset Browser, CR2W editing/saving, New File, JSON, Pack/Install, A05, A07–A08) | `libwkcodec.so` built via `native/CMakeLists.txt` (`boundary-tests` PASS) |
| Windows x64 | **PASS** | **Owner-verified** (Asset Browser, CR2W editing/saving, New File, JSON, Pack/Install, A05, A07 + Recycle Bin, A08) | `oo2ext_7_win64.dll` (via `Oodle.Load`) + upstream `kraken.dll` |
| Linux x64 | **Cross-publish PASS** | Not yet physically tested | Upstream `libkraken.so` packaged |

## Quick start (build from source)

### 1. Prerequisites

- .NET 10 SDK matching [`global.json`](global.json)
- Python 3.11+ and Git
- On ARM64 (macOS / Linux): C++ compiler (Apple Clang or GCC), CMake 3.20+, Ninja (for building `libwkcodec`)

### 2. Bootstrap pinned sibling sources (one command)

WolvenKit Avalonia builds against read-only sibling checkouts of upstream `WolvenKit/WolvenKit` (and `WolvenKit/kraken` + `SIMDe` on ARM64). From inside `WolvenKit.Avalonia/`, run:

```sh
python3 scripts/bootstrap.py
```

This automatically creates the sibling layout next to `WolvenKit.Avalonia/`:

```text
workspace/
├── WolvenKit.Avalonia/       # This repository
├── upstream/                 # WolvenKit/WolvenKit at 8597a211b1d19d25a667489185843fffccd26322
└── native-audit/             # ARM64 only (skipped on x64 unless --with-native is passed)
    └── candidate-A/          # WolvenKit/kraken at f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1
        └── simde/            # Pinned SIMDe submodule
```

To verify your existing checkouts without modifying anything, run `python3 scripts/bootstrap.py --check`.

### 3. Build and run on Linux / Windows (directly with `dotnet`)

After running `python3 scripts/bootstrap.py`:

```sh
# 1. Build upstream WolvenKit.Core and WolvenKit.RED4 once
dotnet build ../upstream/WolvenKit.RED4/WolvenKit.RED4.csproj -c Release

# 2. Build and run WolvenKit.Desktop
dotnet run --project src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release \
  -p:WolvenKitBinaryRoot="$PWD/../upstream"
```

On **Windows PowerShell**, use `-p:WolvenKitBinaryRoot="$((Resolve-Path ..\upstream).Path)"`.

On **Linux ARM64**, also build `libwkcodec.so` from `native/` and copy it next to `WolvenKit.Desktop`:

```sh
cmake -S native -B artifacts/build/native -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build artifacts/build/native
```

### 4. Build, verify, and run on macOS ARM64

From `WolvenKit.Avalonia/`:

```sh
python3 scripts/wolvenkit.py build
python3 scripts/wolvenkit.py verify
python3 scripts/wolvenkit.py run
```

The developer app bundle is staged at `artifacts/phase2/macos-arm64/WolvenKit.app`.

### 5. Solution and tests

There is a single solution file: `WolvenKit.Avalonia.slnx`.

```sh
dotnet build WolvenKit.Avalonia.slnx -c Release -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build"
dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release \
  -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build" \
  -p:WolvenKitReaderCodec="$PWD/artifacts/build/native/libwkcodec.dylib"
```

### 6. Cross-platform self-contained publish

```sh
# Windows x64 (packages upstream kraken.dll)
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r win-x64 --self-contained true \
  -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build" -o artifacts/phase2/win-x64/app

# Linux x64 (packages upstream libkraken.so)
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r linux-x64 --self-contained true \
  -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build" -o artifacts/phase2/linux-x64/app

# Linux ARM64 (also build native/CMakeLists.txt on Linux ARM64 and place libwkcodec.so in native/linux-arm64/)
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r linux-arm64 --self-contained true \
  -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build" -o artifacts/phase2/linux-arm64/app
```

## Documentation

- [Contributing](CONTRIBUTING.md) — workflow, coding conventions, and upstream-first rules.
- [Architecture overview](docs/architecture/overview.md) — in-process host, services, native codec, and project backends.
- [Build guide](docs/building/macos-arm64.md) — prerequisites, pinned checkouts, and troubleshooting.
- [Development workflow](docs/development/workflow.md) — tests, verification, and evidence paths.
- [Dependencies and provenance](docs/dependencies.md) — source pins and third-party review notes.
- [Roadmap](docs/roadmap.md) — completed milestones and next engineering priorities.
