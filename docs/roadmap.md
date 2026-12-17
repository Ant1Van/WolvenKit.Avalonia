# Roadmap

This page describes the **technical direction** of WolvenKit Avalonia, not a release schedule. Its purpose is to distinguish verified functionality from upcoming engineering work.

## Status vocabulary

- **Verified** — implemented and physically tested on the stated OS/architecture.
- **Cross-publish only** — managed publish succeeded from another host; physical runtime verification is still pending.
- **Planned** — intended next work following upstream WolvenKit behavior.

## Completed milestones

### 1. In-process upstream Reader, Asset Browser, A05, A06–A08, and cross-platform runtime
- **Status:** **Verified** on **macOS ARM64**, **Ubuntu 26.04 ARM64**, and **Windows x64** (`linux-x64` cross-publish verified).
- Original `GenericHost`, `AppArchiveManager`, `HashServiceExt`, `ProjectManager`, `Red4ParserService`, `CR2WReader`, and `RedDocumentViewModel` run in-process.
- Asset Browser supports `Game`, `Mods`, `All Sources`, full search (`using:` / `used_by:`), `Copy relative path`, and `Add to Mod` (A08).
- Document view exposes `Properties`, `Imports` (`CR2WFile.Info.GetImports()`), and `Buffers`.
- A05 WolvenKit Resources 2.3.0 supports Download and Import across all three platforms (`Oodle.Decompress` on Windows/Linux x64, `WK_ResourcesDecompress` on macOS/Linux ARM64) with cross-platform local key fallback when macOS Keychain is unavailable.
- A07 Project Explorer supports project creation, folders/files, copy, rename/move, and Delete to system Trash / Recycle Bin on macOS, Linux, and Windows.
- In-process `Kraken_Compress` + `Oodle.Compress` + `CR2WWriter` round-trip verified on ARM64; transitional Encoder IPC, Worker, and Sandbox binaries removed from the application build and solution.

### 2. Upstream CR2W editing, New File catalog, JSON conversion, and Mod packing/installation
- **Status:** **Verified** on **macOS ARM64**, **Ubuntu 26.04 ARM64**, and **Windows x64** (`linux-x64` cross-publish verified).
- Full inline `RedPropertyEditor` (primitives, enums, bitfields, refs, colors, vectors, quaternions, euler angles, world positions, localization strings, `chunkMask`, `CRUID`, and `CVariant` unwrapping) bound directly to upstream `ChunkViewModel.Data`.
- Complete Properties tree operations (handles, polymorphic/abstract array items, duplicate/move/delete/clear, `IDynamicClass` dynamic properties, buffer import/export, JSON copy/paste, CRUID generation, reset to default, expand/collapse all) and `CR2WFile.EmbeddedFiles` management.
- `Save` (`Cmd/Ctrl+S`), `Save As…`, `Save All`, dirty-document close confirmation (document close and window close), and OS default-app opening for non-CR2W project files.
- Upstream `NewFileViewModel` and `NewFileDialog` driven directly by embedded `WolvenKitFileDefinitions.xml` and `FileTypeHelper.FileTypes` (all 80+ CR2W types, TweakDB, ArchiveXL, Redscript, CET Lua).
- Upstream `RedJsonSerializer` / `RedFileDto` CR2W ↔ JSON conversion, Asset Browser multi-select `Add to Mod`, Project Explorer Delete to system Trash / Recycle Bin, and `Pack Mod` / `Install Mod` (including `source/resources/**` and macOS `archive/Mac/mod` mapping) + `Open Packed`.
- Original upstream `TaskBarIcon.ico` integrated across macOS (`.icns`), Windows, and Linux.

### 3. Upstream Modkit RED4 import/export, cross-platform `RedImage`, Tool ViewModels, and Texture Preview
- **Status:** **Verified** on **macOS ARM64** (190 automated tests including real Steam `.xbm`, `.mesh`, `.inkatlas`, and `tweakdb_ep1.bin` round-trips + live GUI acceptance); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Upstream pin updated to `8597a211b1d19d25a667489185843fffccd26322` (`10.0.0-beta.2-nightly.2026-12-13`) with one-command `scripts/bootstrap.py`.
- Cross-platform `RedImage`, `DDSUtils`, and `Texconv` implemented using `BCnEncoder.Net` (MIT) + `SkiaSharp` (MIT) + built-in 32-bit TGA codec (BC1–BC7/DDS ↔ PNG/TGA/BMP/JPEG, XBM/TexArray/CubeMap/EnvProbe, zero Windows dependencies).
- Full upstream `WolvenKit.Modkit/RED4` pipeline (`ModTools : IModTools`, `Export`, `Import`, `Unbundle`, `Pack`, `Rebuild`, `RedConverter`, `Mesh`/`Animation`/`MorphTarget`/`Rig`/`Entity`/`Material`/`Mlmask` tools) linked directly from `upstream/`.
- Upstream **Export Tool** (`ExportViewModel`, `ExportableItemViewModel`), **Import Tool** (`ImportViewModel`, `ImportableItemViewModel`), `ImportExportHelper`, **Tweak Browser** (`TweakBrowserViewModel` + `TweakXL` YAML export), **LocKey Browser** (`LocKeyBrowserViewModel`), **Log** (`LogViewModel` + `AppLogSink`), and **Settings** dialog ported and wired in `GenericHost`.
- Cross-platform **Texture Preview** (`RDTTextureViewModel`: `.xbm`, `.cubemap`, `.texarray`, `.envprobe`, PNG export, in-place `.xbm` texture replacement) and **inkTextureAtlas Part Mapping** (`RDTInkTextureAtlasViewModel`: slot selector, cropped thumbnails, Redscript copy, PNG export) enabled in `RedDocumentViewModel`.

### 4. Upstream Graph Editor backend & interactive 2D Avalonia editor (`.questphase`, `.scene`, `.behavior`)
- **Status:** **Verified** on **macOS ARM64** (192 automated tests including real Steam `.questphase`, `.scene`, and `.behavior` parsing, MSAGL layout, and live mutations + GUI acceptance); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Linked 115+ upstream GraphEditor node wrappers, services (`NodeSelectionService`, `NodePropertiesSelectionService`, `NodePropertyUpdateService`, `GraphClipboardManager`, `TimelineService`, `RedTypeTemplateService`), and `AutomaticGraphLayout` directly from `upstream/`.
- Adapted `RedGraph` (`Quest`, `Scene`, `Behavior`), `QuestPhaseGraphViewModel`, `SceneGraphViewModel`, `BehaviorGraphViewModel`, and `RDTGraphViewModel2` to Avalonia geometry/media types and un-guarded them in `RedDocumentViewModel`.
- Added interactive Avalonia `GraphEditorView` with pan/zoom, macOS trackpad pinch/scroll & right-click context menu, node creation/duplication/deletion, socket drag-to-connect/disconnect, and comment boxes.

### 5. Complete `WolvenKit.Modkit` parity (72/72 upstream files): WScript V8, `RED4/Tasks/*`, `OpusTools`, and `NVorbis`
- **Status:** **Verified** on **macOS ARM64** (197 automated tests including live V8 JavaScript execution via `ScriptService` + `ScriptFunctions`, `ConsoleFunctions.HashTask`, `NVorbis` OGG → 16-bit PCM WAV, and real Steam `audio_2_soundbanks.archive` `OpusTools`/`OpusInfo` export); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Linked all 14 `RED4/Tasks/*.cs` (`IConsoleFunctions` / `ConsoleFunctions`) and all 6 `Scripting/*.cs` (`ScriptService`, `ScriptFunctions`, `ScriptFile`, `ImportExportArgsConverter`, `ScriptRedTypeTemplate*`) directly from `upstream/` (68 linked + 4 cross-platform ports = **72/72** files, 0 unported).
- Integrated `Microsoft.ClearScript.V8` (`7.4.5`, MIT) with platform-conditional `Microsoft.ClearScript.V8.Native.<rid>` (`osx-arm64`, `win-x64`, `linux-x64`, `linux-arm64`) and registered `ScriptService` and `IConsoleFunctions` in `GenericHost`.
- Replaced Windows-only `NAudio` `.wem` → `.wav` decoding in `Uncook.cs` with pure managed `NVorbis` (`0.10.5`, MIT) + 16-bit PCM WAV writer (and `ffmpeg` fallback for `.mp3`), and ported `OpusTools` / `OpusInfo` with cross-platform `opusenc`/`opusdec`/`ffmpeg` resolution.
- Packaged upstream `wwtools.dll` (Windows x64) and `libwwtools.so` (Linux x64) in `WolvenKit.Desktop.csproj` (macOS ARM64 `libwwtools.dylib` is not yet provided by upstream `WolvenKit.Core`).

### 6. Complete `WolvenKit.Common` cross-platform parity (101/102 compiled upstream files): 3D LUT, PhysX/`GeometryCacheService`, `inkWidgetSerializer`, `RedDBContext`
- **Status:** **Verified** on **macOS ARM64** (203 automated tests including real Steam `03_night_city.geometry_cache` PhysX `BV4TriangleMesh`/`ConvexMesh` parsing, real Steam 3D LUT `.xbm` → `.cube` & `512×512` Hald PNG conversion, `inkWidgetSerializer` XML output, and EF Core SQLite `RedDBContext` round-trips); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Covered **101/102** compiled upstream `WolvenKit.Common` files (**91** linked directly from `upstream/` + **10** cross-platform ports; only Windows-only `Extensions/TexHelperExtensions.cs` for `DirectXTexNet.TexHelper` is excluded; the 21 `RED3/**` files are excluded by upstream `WolvenKit.Common.csproj` itself).
- Ported `PhysX/*` (`Structs`, `BV4Tree`, `BV4TriangleMesh`, `ConvexHullData`, `ConvexMesh`) from `SharpDX` to `System.Numerics.Vector3` + sequential `Matrix3x3`, linked `GeometryCacheReader` and `GeometryCacheService` directly from `upstream/`, and registered `GeometryCacheService` in `GenericHost`.
- Implemented cross-platform `RedImage.Lut.cs` and DX10 3D volume DDS decoding in `RedImage.cs` (`SaveToCube`, `GetLutCube`, `CreateFromLutCube`, `SaveToHald`, `GetHaldPreview`, `.cube` file loading).
- Linked `Model/Database/*` (`RedDBContext`, `RedArchive`, `RedFile`, `RedFileUse`) with cross-platform `Microsoft.EntityFrameworkCore.Sqlite` (`9.0.2`, MIT) + `SQLitePCLRaw.lib.e_sqlite3` (`2.1.12-pre20260709125052`), `Conversion/inkWidgetSerializer.cs`, `Services/PercentProgressService.cs`, `ObjectDumper.cs`, and remaining utilities/exceptions/interfaces.

### 7. App-level WScript engine & Script Manager (`AppScriptService`, `AppScriptFunctions`, `WScriptDocumentViewModel`, `ScriptManagerViewModel`)
- **Status:** **Verified** on **macOS ARM64** (207 automated tests including live V8 `wkit.*` host API, `onImportFromJson` hook scripts, `ui.AddMenuItem` + `IScriptableControl`, `ScriptManagerViewModel`, and `WScriptDocumentViewModel`); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Linked 13 upstream scripting files directly (`AppScriptService.Hook`, `AppScriptService.Ui`, `IScriptableControl`, `UiScriptFunctions`, `ScriptFunctionWrapper`, `ScriptSettingsDictionary`, `WScriptDocumentViewModel`, `ViewModels/Scripting/*`, `InteractionEnums`, `ICommandExtensions`, `Enums`) and ported 4 cross-platform files (`AppScriptService`, `AppScriptFunctions`, `ScriptDocumentWrapper`, `ScriptManagerViewModel`).
- Registered `AppScriptService` and `ScriptManagerViewModel` in `GenericHost`, added thread-safe script cache locking, and connected a minimal **Scripts** tab (`ScriptManagerView`) bound directly to the upstream ViewModels.

### 8. App-level CR2W, Project, ArchiveXL & TweakXL tools (`CvmTools`, `DocumentTools`, `ProjectResourceTools`, `TemplateFileTools`, `ArchiveXlItemService`, `InkatlasImageGenerator`)
- **Status:** **Verified** on **macOS ARM64** (211 automated tests including SkiaSharp `InkatlasImageGenerator` icon & `.inkatlas` generation, `ChunkViewModel.SearchAndReplace`, `CvmTools` material operations, `YamlHelper`, `ProjectFileDiff`, `SceneEditingHelper` lipsync helpers, and full `GenericHost` DI resolution); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Linked 30 pure-.NET upstream tool/helper/ViewModel files directly (`CvmTools`, `ICvmTools`, `CvmMaterialTools`, `CvmDependencyTools`, `ChunkViewModel.SearchAndReplace`, `SearchAndReplaceDialogViewModel`, `CvmDropdownHelper`, `TemplateFileTools`, `TemplateFileTools.RadioExt`, `SceneEditingHelper`, `SceneLipsyncTools`, `ArchiveXlItemService`, `YamlHelper`, `ProjectFileDiff`, `ChalkboardService`, `TweakXLDocumentViewModel`, `TweakEntryViewModel`, `RDTTextViewModel`, `HashToolViewModel`, `Constants`, `Equipment_Enums`, `AppFileHelper`, `FilePathHelper`, `TypeHelper`, `ExportArgsWrapper`, `ImportArgsWrapper`, `AddPropFileDialogViewModel`, `AddRadioExtFilesDialogViewModel`, `SelectAnimationPathViewModel`, `TypeSelectorDialogViewModel`) and packaged upstream `Resources/TemplateFiles/**`.
- Ported 5 cross-platform files without WPF/Windows graphics dependencies: `InkatlasImageGenerator` (SkiaSharp replacing `System.Drawing.Bitmap`), `DocumentTools` & `ProjectResourceTools` (stripped `HelixToolkit.SharpDX.Core`), `InkCache` (Avalonia `ResourceDictionary`), and `RedTypeTemplateDropdownViewModel` (Avalonia-compatible sorted collection).
- Registered `ICvmTools`/`CvmTools`, `DocumentTools`, `ProjectResourceTools`, `TemplateFileTools`, `SceneLipsyncTools`, `ArchiveXlItemService`, `MeshTools`, `HashToolViewModel`, and `SearchAndReplaceDialogViewModel` in `GenericHost`.

### 9. UI-readiness Stage A — Full `ChunkViewModel`, `Interactions` (30/30), unblocked Document/LUT/Log ViewModels
- **Status:** **Verified** on **macOS ARM64** (216 automated tests including full `Interactions` 30/30 defaults, `ChunkViewModel` `[RelayCommand]` execution, embedded file create/rename, 3D LUT `.cube` → `.xbm` → `.cube` + Hald PNG roundtrip, and `LogViewModel` WScript Quick-Runner); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Expanded `Interactions.cs` to all 30 upstream delegates (+ 9 wrappers + cross-platform `SetClipboardText`/`ShowSaveFileDialog`/`ShowOpenFileDialog` hooks) and linked 14 pure-.NET upstream dialog/options ViewModels directly.
- Upgraded `ChunkViewModel.cs` to full upstream parity (all 40 `[RelayCommand]` actions wired to `ICvmTools`, `CvmDropdownHelper`, and `RedTypeTemplateService`), deleted 5 outdated local copies (`ContextMenu`, `Descriptor`, `MeshFunctions`, `UserInteractionStates`, `Value`) in favor of direct upstream links (231 linked upstream files + 72 local ports = 303 compiled `WolvenKit.App` files), and added SkiaSharp-backed `UIHelper.GetTextWidth`.
- Unblocked `#if WOLVENKIT_WPF` commands in `RedDocumentViewModel` (`NewEmbeddedFile`/`HandleEmbeddedFile`, `NodeSelectionService` cleanup), `RedDocumentTabViewModel` (`RenameEmbeddedFile`/`ExtractEmbeddedFile`), `RDTDataViewModel` (`OpenImport`, `OnCNameValueChanged` with Avalonia `ValueChangedEventArgs`), `RDTTextureViewModel` (`.cube` 3D LUT export/import & Hald preview, plus 3D volume encoding fix in `RedImage.GetSetupAndBlob3D`), and `LogViewModel` (WScript Quick-Runner).

### 10. UI-readiness Stage B — Complete non-3D `WolvenKit.App` parity (Shell, HomePage, Tools, Controllers, Factories, 2D Document Tabs)
- **Status:** **Verified** on **macOS ARM64** (220 automated tests including full `GenericHost` DI resolution of all Stage B controllers/factories/ViewModels, `.inkwidget` + `.mlmask` 2D tabs, `inkWidgetSerializer` XML export, `RedDocumentViewToolbarModel` context switching, `SectionTimelineViewModel`, cross-platform helpers, and modal lifecycle); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Reached **382** compiled `WolvenKit.App` files (**288** linked directly from `upstream/` + **94** cross-platform ports) with **zero** remaining `#if WOLVENKIT_WPF` guards (3D-only `RDTMeshViewModel` hooks cleanly isolated under `#if PHASE4_3D` and `PropertiesViewModel.Is3DPreviewAvailable => false`).
- Ported & linked cross-platform Controllers/Helpers/Services/Dialogs: `RED4Controller` (with macOS `archive/Mac/mod` and `archive/Mac/hot` support), `MockGameController`, `IGameControllerFactory`/`GameControllerFactory`, `PluginService` (`Octokit 14.0.0`, MIT), `AppIdleStateService`, `FolderPicker`, `Commonfunctions`, `ImageDecoder`, `ProcessHelper`, and all 30+ non-Windows dialog ViewModels.
- Unblocked 2D document tabs & toolbars: `RDTLayeredPreviewViewModel` (`.mlmask`/`.texarray`/`.envprobe` via Avalonia `Bitmap`), `RDTWidgetViewModel` (`.inkwidget` via Avalonia/SkiaSharp + XML export), `RedDocumentViewToolbarModel` (1,170 lines linked directly from `upstream/`), and `SectionTimelineViewModel`.
- Replaced the minimal `AppViewModel.Documents.cs` stub with full upstream `AppViewModel` (+ `AppViewModel.ComplexFiles`, `AppViewModel.WScript`, `AppViewModel.Avalonia`), `MenuBarViewModel`, `RibbonViewModel`, `StatusBarViewModel`, `HomePageViewModel`, `WelcomePageViewModel`, `PluginsToolViewModel`, `AssetBrowserViewModel`, `ProjectExplorerViewModel` + `Watcher`, `PropertiesViewModel`, and all Factories (`Page`/`Dialog`/`Pane`/`Document`), wired into `GenericHost`.

### 11. Stage C — Standalone repository decoupling (`git clone && dotnet build` with zero external checkouts)
- **Status:** **Verified** on **macOS ARM64** (220 managed tests + native `boundary` CTest + `verify.py` `EXIT CODE 0` + isolated fresh-clone build/native proof in a directory with no sibling `upstream/` or `native-audit/`); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Internalized `WolvenKit.Core` and `WolvenKit.RED4` directly into `src/`, added both to `WolvenKit.Avalonia.slnx`, and replaced all `$(WolvenKitBinaryRoot)` binary `<Reference>` entries with direct `<ProjectReference>` across all 10 projects/props files (guarding x64 native libs strictly per-RID in `WolvenKit.Desktop.csproj`).
- Materialized all 447 previously linked `.cs` files (`Common` 91, `Modkit` 68, `App` 288), embedded `.kark`/JSON/XML lookup dictionaries, `TemplateFiles/**`, and `Assets/WolvenKit.ico` into `src/`, and removed `<UpstreamRoot>` and `<WolvenKitBinaryRoot>` from `Directory.Build.props`.
- Vendored the 19 compiled ARM64 Kraken `.cpp`/`.h` sources (with `SHA256SUMS.json` verification) and minimal SIMDe x86/core headers into `native/third_party/`, updated `native/CMakeLists.txt`, `native/prepare_decoder.py`, `scripts/build.py`, `scripts/test.py`, and `scripts/dependencies.py`, and removed retired `scripts/bootstrap.py` and `scripts/prepare_reuse.py`.
- Added root `LICENSE` (GPL-3.0) and `THIRD-PARTY-NOTICES.md` recording exact upstream provenance commits (`WolvenKit@8597a211`, `kraken@f75df7ab`, `SIMDe@e9cc73da`).

### 12. UI Sprints 0–2 — 1:1 MaterialDark Theme, Shell, HomePage, and All 9 Tool Panes
- **Status:** **Verified** on **macOS ARM64** (live visual QA + automated tests + `verify.py` `EXIT CODE 0`); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- Ported exact upstream MaterialDark resource dictionaries (`App.Colors.axaml`, `App.Sizes.axaml`, `App.Icons.axaml`, `App.Styles.axaml`, `App.DockStyles.axaml`), `IconBox` (`Material.Icons.Avalonia`), and 204 vector REDengine `FileIcon` SVGs (`Avalonia.Svg.Skia`).
- Built 1:1 `MainView` (`MenuBarView`, `RibbonView`, `DockingAdapter`, `StatusBarView`, `ActiveOverlay` & `ActiveDialog` layers) and 1:1 `HomePageView` (`WelcomePageView` with pinned/recent color cards, `PluginsToolView`, `SettingsPageView`).
- Built all 9 upstream tool panes: `ProjectExplorerView`, `AssetBrowserView`, `PropertiesView`, `LogView` (with WScript Quick-Runner), `ExportView`, `ImportView`, `TweakBrowserView`, `LocKeyBrowserView`, and `HashToolView`.

### 13. UI Sprint 3 — 1:1 Docking Window Management, CR2W Editor, Graph Workspaces, 2D Viewers & WScript Editor
- **Status:** **Verified** on **macOS ARM64** (249 automated tests PASS / 0 FAIL / 29 SKIP, native ASan boundary + 1,025-segment corpus PASS, `verify.py` `EXIT CODE 0`, and live visual QA across `.questphase`, `.inkatlas`, `.xbm`, and CR2W documents); **Cross-publish verified** on **Windows x64**, **Linux x64**, and **Linux ARM64**.
- **1:1 Upstream Window Management / Docking:** Native OS floating windows (`WolvenHostWindow`), right-pinned AutoHide flyouts (`TweakBrowser`/`LocKeyBrowser` matching `DockStatesDefault.xml`), bidirectional `IDockElement.State` sync, dirty-close confirmation, middle-click tab close, document/tool context menus, and v2 JSON layout persistence (`layout.avalonia.json`).
- **Batch 3A (Core CR2W Editing):** `RedDocumentViewMenuBar` (`Editor Mode`, context-sensitive `Materials`/`Clean up`/`ArchiveXL`/`Appearances`/`Scene` menus, `File Validation`, `Search`), `RedDocumentView` (`#313131` tab strip, `+` embedded files, `WolvenKitRed` active tab), virtualized `RedTreeView` (35+ Shift/Ctrl context menu, Search & Replace), `RedTypeView` (1:1 2-row `RedRefEditor`, `CvmDropdownHelper` dropdowns, `ColorPicker`, interactive `CurveEditorWindow`, `LocalizationStringPopup`, two-step `Delete → Confirm?`), collapsible `ReferenceGraphControl`, and fixed-size `CStatic<T>` mutation guards in `ChunkViewModel`.
- **Batch 3B (1:1 Graph Workspaces & Timeline):** Rewrote `GraphEditorView` to a full-bleed Nodify-style canvas (`20×20`/`160×160` grid, thread-safe `ImmutableSolidColorBrush` 50-pair `GraphNodeStyling`, emoji icons, `Details`, floating `NodeIdText` + `Notable Point`/`Player Involved` pills, `PathType` wire thickness, comment groups with inline edit/resize/8 colors), ported floating searchable `GraphActionPalette` + `GraphNodeCreationCatalog`, `SectionTimelineView`, `NodePropertiesView`, `SceneGraphView`, `QuestPhaseGraphView` (with floating phase `Breadcrumb`), `BehaviorGraphView`, and `RDTGraphView2`.
- **Batch 3C (2D Media Viewers & WScript Editor):** `ImageCanvas`, `RDTTextureView` (`.xbm`/LUT `.cube`), `RDTInkAtlasView` (clickable cyan sprite overlays, live `PartName` edit, Redscript snippet, PNG export), `RDTLayeredTextureView` (`.mlmask`/`CTextureArray`/`CReflectionProbeDataResource`), full 2D `RDTWidgetView` (`.inkwidget` renderer, pixel grid, Style/Theme, Animations, live `inkTextWidgets` edit, XML & PNG export), and `WScriptDocumentView` (`AvaloniaEdit` + bundled `JavaScript-DarkMode.xshd` + host-object autocomplete + `Run`/`Debug`/`Stop`/`Reload UI`).

## Next engineering priorities

### 1. UI Sprint 4 — Dialogs, Wizards, `Interactions.cs` & Audio Player
- Port the 13 in-window overlay dialogs (`ActiveDialog`), 28 modal wizard windows, and wire all 30 `Interactions.cs` delegates in `MainView`, plus cross-platform `AudioPlayerView` for `Properties → Audio`.

### 2. UI Sprint 5 — Final 1:1 Polish & Legacy Cleanup
- Retire legacy prototype `MainWindow.axaml` / `TexturePreviewView.cs`, verify all `MenuBar`/`Ribbon` actions end-to-end, Growl/Toast notifications, and UI scale parity.

### 3. Phase 4 — Cross-platform 3D rendering architecture (`RDTMeshView`)
- Shared REDengine scene preparation layer (geometry, materials, textures, skeletons, shaders) feeding a unified cross-platform Vulkan backend (+ bundled MoltenVK on macOS ARM64).

### 4. Cross-platform physical runtime & CI
- Physically verify the new 1:1 Avalonia UI, Modkit, Graph Editor, and WScript features on **Windows x64**, **Linux ARM64**, and **Linux x64** (`libkraken.so`).
- Expand automated cross-platform CI across macOS ARM64, Windows x64, and Linux.

## Historical records

- [Historical Worker architecture](architecture/worker-architecture-history.md)
- [macOS Reader migration report](architecture/reader-migration-report.md)
- [macOS acceptance and paired measurements](architecture/reader-acceptance-macos.md)
- [A05 SQLite upstream audit](architecture/a05-sqlite-upstream-audit.md)
