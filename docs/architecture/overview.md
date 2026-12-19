# Architecture overview

WolvenKit Avalonia ports the pinned upstream [WolvenKit](https://github.com/WolvenKit/WolvenKit) (`0ec593aa569ed90e91ea54e7abf353135740233b`, v10.0.0) desktop application to Avalonia (.NET 10, Avalonia 12.1.6) using the original **in-process architecture**.

## In-process Desktop architecture

The Desktop `GenericHost` registers the original archive, hash, project, scripting, modkit, and parser services directly in-process. The Asset Browser queries `AppArchiveManager` directly. Opening a resource passes the selected `FileEntry` to `AppViewModel`, which extracts and parses it in-process through `Red4ParserService` and `CR2WReader`, opening the matching 1:1 Avalonia document tabs (`RDTDataView`, `RDTTextureView`, `RDTInkAtlasView`, `RDTLayeredTextureView`, `RDTWidgetView`, `QuestPhaseGraphView`, `SceneGraphView`, `BehaviorGraphView`, `WScriptDocumentView`).

Dependency lookups (**Find used files** / **Find files using this**, and `using:` / `used_by:` search terms) query the installed **WolvenKit Resources 2.3.0** SQLite database through `RedDBContext` and `AppArchiveManager`, matching upstream behavior without live archive scanning.

```mermaid
flowchart LR
    A[Avalonia Desktop] --> B[GenericHost DI]
    B --> C[AppArchiveManager & HashServiceExt]
    B --> D[ProjectManager]
    A --> E[AppViewModel]
    C --> E
    E --> F[FileEntry & Red4ParserService]
    F --> G[CR2WReader & RedDocumentViewModel]
    C --> H[WolvenKit Resources 2.3.0 SQLite]
    B --> I[Native Oodle / Kraken & wwtools]
```

See [ADR 0007](adr/0007-use-the-upstream-in-process-reader.md) for the architectural decision behind the in-process design.

## Component responsibilities

| Project | Responsibility |
| --- | --- |
| `WolvenKit.Core` | Archive compression (`Oodle`/`KrakenNative`), Wwise `.wem` P/Invoke (`Wem`), hashing (`FNV1A`, `CRC32`, `Murmur3`), lookup dictionaries, and file-path validation |
| `WolvenKit.RED4` | CR2W binary reader/writer (`CR2WReader`, `CR2WWriter`), `ArchiveWriter`, RED4 type reflection, and resource schemas |
| `WolvenKit.Common` | Cross-platform `RedImage` (`BCnEncoder.Net` + `SkiaSharp` + 32-bit TGA + 3D LUT `.cube`), PhysX `BV4TriangleMesh`/`ConvexMesh` & `GeometryCacheService`, `inkWidgetSerializer`, and EF Core SQLite `RedDBContext` |
| `WolvenKit.Modkit` | `ModTools` (`Export`/`Import`/`Unbundle`/`Pack`/`Rebuild`), `IConsoleFunctions`, V8 `ScriptService`, `NVorbis` WAV export, and `OpusTools`/`OpusInfo` |
| `WolvenKit.App` | Upstream shell, HomePage, tool pane, document, graph editor, and dialog ViewModels/services (`AppViewModel`, `ProjectManager`, `AppScriptService`, `PluginService`, `RED4Controller`, `Interactions`) |
| `WolvenKit.Codec` | Cross-platform native Kraken/Oodle resolver (`osx-arm64`, `linux-arm64`, `win-x64`, `linux-x64`) binding `KrakenNative` to `libwkcodec.*` or upstream `kraken.dll` / `libkraken.so` |
| `WolvenKit.Desktop` | `GenericHost`, Avalonia MaterialDark theme (`App.Colors`/`App.Sizes`/`App.Styles`/`App.DockStyles`), `MainView`, `DockingAdapter` (`Dock.Avalonia`), all 9 tool panes, CR2W/graph/2D/audio/WScript views, 30/30 `Interactions` dialogs, and platform entry points (`Avalonia.Native`, `Avalonia.Win32`, `Avalonia.X11`) |

## Native libraries (`native/`)

- **Windows x64:** Uses upstream `Oodle.Load(settings.GetRED4OodleDll())` (`oo2ext_7_win64.dll` from the game installation) when available, with upstream `kraken.dll` and `wwtools.dll` packaged alongside `WolvenKit.Desktop.exe`.
- **macOS ARM64 & Linux ARM64:** Uses `native/CMakeLists.txt` to build `libwkcodec.dylib` / `libwkcodec.so` (from vendored Kraken + SIMDe sources, exporting `Kraken_Compress`, `Kraken_Decompress`, `WK_ResourcesDecompress`) and `libwwtools.dylib` / `libwwtools.so` (from vendored `ww2ogg` + `revorb` + static `libogg`/`libvorbis`, exporting `get_wem_to_ogg_size` and `wem_to_ogg`).
- **Linux x64:** Packages upstream `libkraken.so` and `libwwtools.so` alongside `WolvenKit.Desktop`.
