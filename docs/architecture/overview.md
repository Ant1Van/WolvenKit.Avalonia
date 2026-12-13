# Architecture overview

WolvenKit Avalonia ports the pinned upstream [WolvenKit](https://github.com/WolvenKit/WolvenKit) (`8597a211b1d19d25a667489185843fffccd26322`) desktop application to Avalonia using the original **in-process architecture**.

## Current in-process Desktop architecture

The Desktop `GenericHost` registers the original archive, hash, project, and parser services directly in-process. The Asset Browser queries the original `AppArchiveManager` source cache. Opening a resource passes the selected `FileEntry` to the original shell (`AppViewModel`), which extracts and parses it in-process through `Red4ParserService` and `CR2WReader`. The Avalonia document view binds the original `RedDocumentViewModel` tabs, `Imports`, and `Buffers`.

Dependency lookups (**Find used files** / **Find files using this**, and `using:` / `used_by:` search terms) query the installed **WolvenKit Resources 2.3.0** SQLite database through the original archive source cache, matching upstream behavior without live archive scanning.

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
    B --> I[Native Oodle / Kraken Codec]
```

See [Reader in-process implementation details](reader-in-process.md) and [ADR 0007](adr/0007-use-the-upstream-in-process-reader.md).

## Component responsibilities

| Component | Responsibility |
| --- | --- |
| `WolvenKit.Desktop` | `GenericHost`, Avalonia views (`MainWindow`, `ProjectExplorerView`, `ImportExportToolView`, `TexturePreviewView`, `InkTextureAtlasView`, `ToolsPanelViews`, dialogs), platform entry points (`Avalonia.Native`, `Avalonia.Win32`, `Avalonia.X11`), and startup codec initialization |
| `WolvenKit.App`, `WolvenKit.Common`, `WolvenKit.Modkit` | Pinned upstream archive, hash, project, shell, document, and tool ViewModels/services (`ModTools`, `ExportViewModel`, `ImportViewModel`, `TweakBrowserViewModel`, `LocKeyBrowserViewModel`, `LogViewModel`, `RDTTextureViewModel`, `RDTInkTextureAtlasViewModel`) plus cross-platform `RedImage` (`BCnEncoder.Net` + `SkiaSharp` + 32-bit TGA) and minimal OS path adaptations |
| `WolvenKit.Core` & `WolvenKit.RED4` | Prebuilt pinned upstream assemblies for archive extraction, CR2W reading/writing, compression, and RED4 type reflection |
| `WolvenKit.Codec` | Cross-platform native Kraken/Oodle resolver (`osx-arm64`, `linux-arm64`, `win-x64`, `linux-x64`) binding `KrakenNative` to `libwkcodec.*` or upstream `kraken.dll` / `libkraken.so` |
| `WolvenKit.Presentation` & `WolvenKit.Application` | Avalonia workbench ViewModel, Asset Browser scope/search commands, and A05 orchestration |
| `WolvenKit.Projects` | Cross-platform project workspace & file operations: macOS (APFS + Trash), Windows (NTFS + Recycle Bin via `SHFileOperationW`), Linux (standard .NET FS + XDG Trash) |
| `WolvenKit.Relationships` | Official WolvenKit Resources 2.3.0 download/import, KARK decoding (`Oodle.Decompress` on Windows/Linux x64, `WK_ResourcesDecompress` on ARM64), and SQLite dependency queries |

## Native codec and compression

- **Windows x64:** Uses upstream `Oodle.Load(settings.GetRED4OodleDll())` (`oo2ext_7_win64.dll` from the game installation) when available, with upstream `kraken.dll` packaged alongside `WolvenKit.Desktop.exe`.
- **macOS ARM64 & Linux ARM64:** Uses `native/CMakeLists.txt` to build `libwkcodec.dylib` / `libwkcodec.so` from the pinned Kraken + SIMDe sources, exporting `Kraken_Compress`, `Kraken_Decompress`, and `WK_ResourcesDecompress`.
- **Linux x64:** Packages upstream `libkraken.so` alongside `WolvenKit.Desktop`.

## Historical architecture

The pre-migration [Worker architecture history](worker-architecture-history.md) documents the earlier out-of-process Worker, IPC, and Sandbox design that has been superseded by the in-process architecture. See [macOS acceptance and comparison](reader-acceptance-macos.md) for the paired performance measurements between the historical Worker and the in-process Reader.
