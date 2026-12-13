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

## Next engineering priorities

### 1. `WolvenKit.Modkit` import/export pipelines (Backend)
- Port upstream `WolvenKit.Modkit/RED4` export and import tools (`.mesh`/`.anims`/`.morphtarget` ↔ glTF/GLB, `.xbm`/`.mlmask`/`.inkatlas` ↔ PNG/TGA/DDS, `.wem`, Uncook) with cross-platform texture/image backends.

### 2. Upstream tool ViewModels and Avalonia UI shell (Backend + UI)
- Port upstream `WolvenKit.App` tool ViewModels without WPF coupling: **Tweak Browser**, **LocKey Browser**, **Import/Export Tool**, **Settings**, **Log/Console**, and **Launch Profiles**.
- Port the Avalonia UI shell toward an upstream-style dockable multi-pane layout, themes, and file-type icons.

### 3. Visual editors (deferred platform blockers)
- **Texture preview:** Upstream `RDTTextureViewModel` / `RedImage` uses `DirectXTexNet` (Windows x64 `DirectXTexNetImpl.dll`). Preserve upstream predicates and integration points while introducing a cross-platform texture decode/display path.
- **3D / mesh / entity / world viewers:** Upstream uses `HelixToolkit.Wpf.SharpDX` and WPF Media3D. Preserve upstream `RedDocumentViewModel` tab wiring for the Avalonia 3D viewport port.

### 4. Upstream revision sync, Linux x64 physical runtime, and CI
- Evaluate updating the pinned `WolvenKit/WolvenKit` revision (`c6065b22`) to incorporate newer upstream patches once aligned with contributors.
- Physically verify the `linux-x64` self-contained build (`libkraken.so`) on an x86_64 Linux host.
- Expand automated cross-platform CI across macOS ARM64, Windows x64, and Linux.

## Historical records

- [Historical Worker architecture](architecture/worker-architecture-history.md)
- [macOS Reader migration report](architecture/reader-migration-report.md)
- [macOS acceptance and paired measurements](architecture/reader-acceptance-macos.md)
- [A05 SQLite upstream audit](architecture/a05-sqlite-upstream-audit.md)
