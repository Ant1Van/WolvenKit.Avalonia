# WolvenKit Avalonia

**A cross-platform Avalonia port of the original WolvenKit desktop application for Cyberpunk 2077 modding (Windows, macOS, Linux).**

WolvenKit Avalonia ports the pinned [WolvenKit](https://github.com/WolvenKit/WolvenKit) (`8597a211b1d19d25a667489185843fffccd26322`) in-process architecture to Avalonia (.NET 10, Avalonia 12.1.6), directly reusing original upstream `Core`, `RED4`, `Common`, `Modkit`, and `App` implementations wherever technically possible.

The Desktop application runs original `GenericHost`, `AppArchiveManager`, `HashServiceExt`, `ProjectManager`, `Red4ParserService`, `CR2WReader`, `RedDocumentViewModel`, `Oodle`/`KrakenNative` compression, and WolvenKit Resources 2.3.0 dependency lookups directly in-process.

> **Development status:** Active port. The in-process Desktop application (Asset Browser, CR2W reader/editor/writer, New File catalog, CR2W ↔ JSON conversion, A05 WolvenKit Resources 2.3.0, Project Workspace & Explorer, Pack/Install Mod) has been runtime-verified on **macOS ARM64**, **Ubuntu 26.04 ARM64**, and **Windows x64**. See [Architecture](docs/architecture/overview.md) and [Roadmap](docs/roadmap.md).

## Relationship to the original WolvenKit

This project builds on work by the original WolvenKit developers and the Cyberpunk 2077 modding community. `WolvenKit.Avalonia` is a **standalone, self-contained repository** (licensed under [GPL-3.0](LICENSE)): the `WolvenKit.Core`, `WolvenKit.RED4`, `WolvenKit.Common`, `WolvenKit.Modkit`, and `WolvenKit.App` sources, lookup dictionaries, templates, and ARM64 Kraken + SIMDe codec sources live directly in this repository with full provenance recorded in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and [Dependencies and provenance](docs/dependencies.md).

## Current capabilities

| Area | Available now | Notes |
| --- | --- | --- |
| 1:1 WolvenKit Shell, HomePage & Docking (`Dock.Avalonia`) | Upstream MaterialDark theme (`App.Colors`, `App.Sizes`, `App.Icons`, `App.Styles`, `App.DockStyles`), `MainView` with `MenuBarView`, `RibbonView`, `StatusBarView`, `HomePageView` (`WelcomePageView`, `PluginsToolView`, `SettingsPageView`), and `DockingAdapter` with native OS floating windows (`WolvenHostWindow`), AutoHide edge flyouts (`TweakBrowser`/`LocKeyBrowser` right-pinned), drag-to-dock, tab context menus, middle-click close, dirty-close guard, and v2 JSON layout persistence (`layout.avalonia.json`) | 1:1 parity with upstream `DockStatesDefault.xml` & `DockingAdapter.xaml`; 204 REDengine vector `FileIcon` SVGs + `IconBox` |
| 1:1 Tool Panes (9/9) | `ProjectExplorerView` (`SOURCE`/`archive`/`raw`/`RESOURCES` tabs, flat/tree toggle, hover actions, Shift-aware 22+ context menu), `AssetBrowserView` (`Mod Browser` toggle, virtualized folder tree & file table), `PropertiesView` (`Properties`, `Image`, `Audio`, Phase 4 `Mesh` slot), `LogView` (level filters + WScript Quick-Runner), `ExportView`, `ImportView`, `TweakBrowserView` (`Records`/`Flats`/`Queries`/`Groups` + TweakXL YAML), `LocKeyBrowserView`, and `HashToolView` | Backed directly by upstream `AppArchiveManager`, `ProjectExplorerViewModel`, `ExportViewModel`, `ImportViewModel`, `TweakBrowserViewModel`, `LocKeyBrowserViewModel`, `LogViewModel`, and `HashToolViewModel` |
| 1:1 CR2W Document Editor (`RedDocumentView`) | Context-aware `RedDocumentViewMenuBar` (`Easy`/`Default`/`Advanced` mode, `Materials`, `Clean up`, `ArchiveXL`, `Appearances`/`Components`, `Scene`, `Generate CRUID`, `Regenerate Ids`, `File Validation`, `Search`), `#313131` tab strip with `+` embedded files, virtualized `RedTreeView` (Shift/Ctrl 35+ context menu, inline `IRedRef` & curve buttons, Search & Replace), `RedTypeView` (1:1 2-row `RedRefEditor`, `CvmDropdownHelper` autocomplete, `ColorPicker`, interactive `CurveEditorWindow`, `LocalizationStringPopup`, two-step `Delete → Confirm?`), and collapsible interactive `ShowReferenceGraph` canvas | Uses upstream `Red4ParserService`, `CR2WReader`, `CR2WWriter`, `RedDocumentViewModel`, `RedDocumentViewToolbarModel`, and full 40-command `ChunkViewModel` (with fixed-size `CStatic<T>` mutation guards) |
| 1:1 Graph Workspaces & Timeline (`.questphase`, `.scene`, `.behavior`) | Full-bleed Nodify-style `GraphEditorView` (`20×20` + `160×160` vector grid, 50-pair `GraphNodeStyling` colored headers/bodies via thread-safe `ImmutableSolidColorBrush`, emoji icons, `Details`, floating `NodeIdText` + `Notable Point`/`Player Involved` pills, `PathType` wire thickness, comment groups with inline rename/resize/8 colors), floating searchable `GraphActionPalette` (`Space`/RMB) + `GraphNodeCreationCatalog`, `SceneGraphView` + interactive `SectionTimelineView`, `QuestPhaseGraphView` (with floating phase `Breadcrumb`), `BehaviorGraphView`, `RDTGraphView2`, and `NodePropertiesView` | Verified on macOS ARM64 with real Steam `.questphase`, `.scene`, and `.behavior` files (cross-publish verified on Windows/Linux) |
| 1:1 2D Media Viewers, Audio Player & WScript Editor | Shared zoom/pan/checkerboard `ImageCanvas`, `RDTTextureView` (`.xbm`/LUT `.cube` import/export, PNG export, in-place texture replace, parallel BC decode + direct RGBA `WriteableBitmap`), `RDTInkAtlasView` (clickable cyan sprite overlays, slot selector, live `PartName` rename, Redscript snippet, PNG sprite export), `RDTLayeredTextureView` (`.mlmask`/`CTextureArray`/`CReflectionProbeDataResource` layer gallery), full 2D `RDTWidgetView` (`.inkwidget` preview canvas, pixel grid, `Style`/`Theme`, `Animations`, live `inkTextWidgets` editing, XML & PNG export), `AudioPlayerView` (`Spectrum Analyzer` / `Polygon WaveForm` / `Polyline WaveForm` PCM visualizer + Play/Pause/Stop in `Properties → Audio`), and `WScriptDocumentView` (`AvaloniaEdit` with bundled `JavaScript-DarkMode.xshd`, host-object autocomplete, `Run`/`Debug`/`Stop`/`Reload UI`) | Backed by cross-platform `RedImage` (`BCnEncoder.Net` + `SkiaSharp`), `AvaloniaEdit`, `NVorbis`, and `Microsoft.ClearScript.V8` |
| 1:1 Dialogs, Modding Wizards & `Interactions` (30/30) | All 12 non-MSIX `ActiveDialog` overlays (`ProjectWizardView`, `ProjectSettingsDialogView`, `MarkdownInfoDialogView`, `NewFileView`, `TypeSelectorDialog`, `CreateTemplateFromChunkDialog`, `RedTypeTemplateManagerView`, `ScriptManagerView`, `SoundModdingView`, `ExtractEmbeddedFileDialog`, `ImportArgsDialog`, `ExportArgsDialog`), 26 modal wizard/tool windows (ArchiveXL Clothing, Photo Mode, `.inkatlas`, Prop, Quest, RadioEXT, Player Head, Add Items to Store, Copy Mesh Appearances, Launch Profiles, Depot Generator, Choose Collection, Save Game Selection, Component Property/Duplicate/Delete, Create Materials, Convert Hair to CCXL, Facial Animations, Rename & Refactor, Search & Replace, Scene/Dialogue Import, Script Settings, Localization Entry), and 30/30 `Interactions.*` delegates wired with zero stubs | Backed directly by upstream `AppViewModel.ComplexFiles`, `RedDocumentViewMenuBar`, `MenuBarView`, `FilterableDropdownControl`, `FilterableChecklistControl`, and `RedTypeTemplateDropdown` |
| New File catalog, CR2W ↔ JSON & Pack/Install | Upstream `New File…` catalog (80+ CR2W types, TweakDB, ArchiveXL, Redscript, Lua), `RedJsonSerializer` CR2W ↔ JSON conversion, `Pack Mod` / `Install Mod` (macOS `archive/Mac/mod` mapping), WolvenKit Resources 2.3.0 (`using:`/`used_by:` SQLite), and native OS Trash/Recycle Bin project workspace | Verified on macOS ARM64, Ubuntu 26.04 ARM64, and Windows x64 |
| Common (101/102) & Modkit (72/72) parity | Complete cross-platform `WolvenKit.Common` (`RedImage.Lut`, PhysX `BV4TriangleMesh`/`ConvexMesh` & `GeometryCacheService`, `inkWidgetSerializer`, EF Core SQLite `RedDBContext`) and `WolvenKit.Modkit` (`ModTools`, `Export`/`Import`/`Unbundle`/`Pack`/`Rebuild`, `IConsoleFunctions`, V8 `ScriptService`, `NVorbis` WAV, `OpusTools`/`OpusInfo`, `wwtools` `.wem` → `.ogg`/`.wav` on all platforms) | 256+ automated tests PASS (including `UiSprint4DialogTests`) + native ASan boundary PASS |
| Native libraries (`native/`) | In-process `Kraken_Decompress` / `Kraken_Compress` + `CR2WWriter` / `ArchiveWriter` round-trip, and native `wwtools` (`ww2ogg` + `revorb` + static `libogg`/`libvorbis`) `.wem` → `.ogg` decoding | `libwkcodec.dylib` + `libwwtools.dylib` (macOS ARM64), `libwkcodec.so` + `libwwtools.so` (Linux ARM64), `oo2ext_7_win64.dll`/`kraken.dll` + `wwtools.dll` (Windows x64), `libkraken.so` + `libwwtools.so` (Linux x64) |

### Not yet implemented

- **UI Sprint 5 — Final shell polish & legacy prototype cleanup** (retiring legacy `MainWindow.axaml` / `TexturePreviewView.cs` / `NewFileDialog.cs` / `ProjectSettingsDialog.axaml`, Growl notification styling polish, and UI scale audit).
- **Phase 4 — 3D mesh/entity/world viewport (`RDTMeshView`)** (cross-platform Vulkan + MoltenVK backend under evaluation alongside shared REDengine scene preparation).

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
- Git (and Python 3.11+ on ARM64 for native codec preparation / macOS bundle scripts)
- On ARM64 (macOS / Linux): C++ compiler (Apple Clang or GCC), CMake 3.20+, Ninja (for building `libwkcodec` from `native/`)

No external sibling repositories or bootstrap scripts are required — `git clone` contains everything needed to build and test.

### 2. Build and run on Windows / Linux (directly with `dotnet`)

```sh
git clone https://github.com/Ant1Van/WolvenKit.Avalonia.git
cd WolvenKit.Avalonia
dotnet run --project src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release
```

On **Linux ARM64**, also build `libwkcodec.so` from `native/` and place it in `native/linux-arm64/` next to `WolvenKit.Desktop`:

```sh
cmake -S native -B artifacts/build/native -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build artifacts/build/native
```

### 3. Build, verify, and run on macOS ARM64

From `WolvenKit.Avalonia/`:

```sh
python3 scripts/wolvenkit.py build
python3 scripts/wolvenkit.py verify
python3 scripts/wolvenkit.py run
```

The developer app bundle is staged at `artifacts/phase2/macos-arm64/WolvenKit.app`.

### 4. Solution and tests

There is a single standalone solution file: `WolvenKit.Avalonia.slnx`.

```sh
dotnet build WolvenKit.Avalonia.slnx -c Release
dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release
# On macOS ARM64 (with built native codec):
dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release \
  -p:WolvenKitReaderCodec="$PWD/artifacts/build/native/libwkcodec.dylib"
```

### 5. Cross-platform self-contained publish

```sh
# Windows x64 (packages kraken.dll + wwtools.dll)
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r win-x64 --self-contained true \
  -o artifacts/phase2/win-x64/app

# Linux x64 (packages libkraken.so + libwwtools.so)
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r linux-x64 --self-contained true \
  -o artifacts/phase2/linux-x64/app

# Linux ARM64 (also build native/CMakeLists.txt on Linux ARM64 and place libwkcodec.so in native/linux-arm64/)
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r linux-arm64 --self-contained true \
  -o artifacts/phase2/linux-arm64/app
```

## Documentation

- [Contributing](CONTRIBUTING.md) — workflow, coding conventions, and upstream-first rules.
- [Architecture overview](docs/architecture/overview.md) — in-process host, services, native codec, and project backends.
- [Build guide](docs/building/macos-arm64.md) — prerequisites, pinned checkouts, and troubleshooting.
- [Development workflow](docs/development/workflow.md) — tests, verification, and evidence paths.
- [Dependencies and provenance](docs/dependencies.md) — source pins and third-party review notes.
- [Roadmap](docs/roadmap.md) — completed milestones and next engineering priorities.
