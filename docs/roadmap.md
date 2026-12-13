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

## Next engineering priorities

### 1. In-process CR2W editing and saving UI
- Wire upstream `RedDocumentViewModel` property editing, dirty-state tracking, and `CR2WWriter` save flows into the Avalonia document view.
- Verify round-trip edits against pinned upstream output on macOS, Linux, and Windows.

### 2. Mod packing and archive building UI
- Wire upstream `ArchiveWriter` / `ModTools.Pack` into the Project workspace using the verified in-process `Oodle.Compress` / `Kraken_Compress` path.

### 3. Visual editors (deferred platform blockers)
- **Texture preview:** Upstream `RDTTextureViewModel` / `RedImage` uses `DirectXTexNet` (Windows x64 `DirectXTexNetImpl.dll`). Preserve upstream predicates and integration points while introducing a cross-platform texture decode/display path.
- **3D / mesh / entity / world viewers:** Upstream uses `HelixToolkit.Wpf.SharpDX` and WPF Media3D. Preserve upstream `RedDocumentViewModel` tab wiring for the Avalonia 3D viewport port.

### 4. Linux x64 physical runtime check and broader CI
- Physically verify the `linux-x64` self-contained build (`libkraken.so`) on an x86_64 Linux host.
- Expand automated cross-platform CI across macOS ARM64, Windows x64, and Linux.

## Historical records

- [Historical Worker architecture](architecture/worker-architecture-history.md)
- [macOS Reader migration report](architecture/reader-migration-report.md)
- [macOS acceptance and paired measurements](architecture/reader-acceptance-macos.md)
- [A05 SQLite upstream audit](architecture/a05-sqlite-upstream-audit.md)
