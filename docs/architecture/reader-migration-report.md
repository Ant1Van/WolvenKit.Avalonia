# Reader Migration Report

## Summary

The standard macOS ARM64 Release in worktree `codex/reader-in-process` loads archives, extracts CR2W files, and builds documents directly in-process inside Desktop. Implementations are taken from pinned WolvenKit `c6065b22f70cb0a53913f5440d112ab1b7dd00a4`. An acceptance profile with official Resources 2.3.0 and 69 Steam archives was prepared. The legacy Worker Reader was reproduced for comparison from `aaa872329a9bcfedcc4ff1923f1c7715c9d45c8c`.

## Alignment with Original Architecture

| Original component | Integration in Avalonia |
| --- | --- |
| `GenericHost` | Desktop constructs its main window from Host and starts deferred CRUID and `HashServiceExt` initialization in the original order. |
| `ArchiveManager`, `AppArchiveManager`, `ArchiveReader` | Original manager holds live archive entries and `SourceCache`. Directory selection accounts for the macOS Steam layout. `ArchiveReader` ships with original Core/RED4. |
| `ProjectManager` | Original service opens projects, updates `FileSystemArchive`, executes automatic legacy migration, and saves the active project before switching. |
| `AppViewModel`, `Red4ParserService`, `CR2WReader` | On open, the original shell extracts the selected `FileEntry` and the parser builds a typed `CR2WFile`. |
| `RedDocumentViewModel`, tab factories, and `ChunkViewModel` | Original lifecycle constructs data and embedded tabs. Avalonia binds them to its property tree and document selection. |
| `Oodle`, `KrakenNative` | Decoder selection flows through original Core. Native binary loading uses the platform entry point. |

## Current Architecture

```mermaid
flowchart LR
    H[Desktop Generic Host] --> S[Singletons: archives, hashes, project, and shell]
    H --> T[Transients: loader, RED4 parser, and factories]
    S --> C[SourceCache and FileSystemArchive]
    C --> B[Asset Browser and A05]
    C --> D[Open documents in shell]
    T --> D
    D --> F[CR2WFile, data, embedded, and buffers]
    T --> N[Core/RED4 and native decoder]
```

The archive manager is registered once for both interfaces. Shell holds open documents; switching tabs reuses the already parsed instance. [Architecture overview](overview.md) · [ADR 0007](adr/0007-use-the-upstream-in-process-reader.md)

## Source Reuse

`ProjectManager`, `HashServiceExt`, `ArchiveManagerLoader`, Common parser, base document models, and services are wired from pinned upstream sources. Archive discovery adds the `archive/Mac` path and macOS path separators. WPF adaptations cover the dispatcher, notifications, property presentation, and visual-tab integration points. A05 uses the official WolvenKit Resources 2.3.0 SQLite database directly without live-scanning fallback. 69 directly linked files were verified against the pinned commit; local copies and diffs are recorded in `benchmark/upstream-source-inventory.tsv` and `benchmark/upstream-source-diff.txt` inside the acceptance directory. [Source provenance and platform adaptations](reader-in-process.md#source-provenance)

## Removal of Reader Worker and Transitional Encoder IPC

Desktop no longer invokes Reader Worker, supervisor, sandbox, Reader IPC, disk catalog projections, remote document sessions, or DTO property traversal. Transitional Encoder IPC (`MacEncoding`, `build_encoder_ipc.py`) and Worker/Sandbox projects have also been removed from the solution and standard build/verify pipeline. [Worker architecture history](worker-architecture-history.md)

## Functional Checks

- Host tests confirm service lifetimes, shared manager across both archive interfaces, and deferred dictionary loading. A Base/EP1 fixture verifies coexistence and EP1 precedence on identical hashes.
- In the standard window with full Steam, `04_main_menu.areas`, `wst_ep1_ctz_110_scene.json`, and `fx_cutout.mesh` opened from three archives. Tests cover document switching, stored/compressed CR2W, properties, embedded files, and buffers.
- Both A05 commands (`Find used files` and `Find files using this`) returned WolvenKit Resources results (1 outgoing and 5 incoming for `fx_cutout.mesh`). Missing or corrupt Resources databases surface explicit upstream error messages without falling back to live archive scanning.
- On project copies, the standard Host confirmed automatic legacy script migration, `ProjectArchive` swap, and saving modified metadata of A when opening B.

## Performance

Medians of standard Release builds on Apple M2 Pro with the same Steam corpus and byte-identical native decoder:

| Operation | Worker | In-process |
| --- | ---: | ---: |
| First visible page, fresh profile | 2.37 s | 5.66 s |
| Full catalog, fresh profile | 54.84 s | 4.89 s |
| Full catalog, warm profile | 1.01 s | 4.26 s |
| Peak startup RSS, fresh profile | 518 MiB | 1,762 MiB |
| First CR2W open in cycle | 3,038.89 ms | 0.70 ms |
| Find Uses with Resources installed | 8.03 ms | 128.98 ms |
| Find Using with Resources installed | 14.66 ms | 158.48 ms |

In the document series, baseline sent 15 `OpenDocument` requests, launched 16 Workers, and logged 26 IPC commands (with 15 `HashService.Load` calls). The in-process candidate recorded 1 deferred initialization and 0 Worker launches / 0 IPC requests. Full medians, min/max, post-close memory, raw events, and reproduction scripts are in `artifacts/reader-acceptance/2026-11-27/benchmark`.

## Native Codec and Process Boundary

On ARM64, dictionaries, a compressed Steam segment by hash, Base/EP1 reads, the native ASan boundary test, and the 1,025-segment corpus were verified. Standard packaging passed `scripts/verify.py`, including ABI and `WK_ResourcesDecompress`. Decoder and reader run in-process with Desktop's permissions. [ADR 0007](adr/0007-use-the-upstream-in-process-reader.md)

## Platforms

| Platform | Build | Runtime and acceptance |
| --- | --- | --- |
| macOS ARM64 | Standard bundle and native binary verification passed | Steam, CR2W, and official A05 verified locally and accepted by owner (2026-12-13). |
| Windows x64 | Self-contained managed publish passed | Desktop, Oodle, and A05 require runtime verification on Windows. |
| Linux ARM64 | Self-contained managed publish passed | Desktop and A05 require runtime verification on Linux. Historical native decoder lacks `WK_ResourcesDecompress`. |
| Linux x64 | Self-contained managed publish passed | Desktop, native decoder, and A05 require runtime verification on Linux. |

## Open Limitations

Visual tabs requiring WPF Media3D / HelixToolkit and texture previews requiring Windows x64 DirectXTexNet are deferred with owner approval. Original predicates and factory integration points are preserved. [Integration points and repro commands](reader-in-process.md#document-viewers)
