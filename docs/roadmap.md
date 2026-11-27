# Roadmap

This page describes the **technical direction** of WolvenKit Avalonia, not a release schedule. Its purpose is to distinguish the workbench that exists today from features that still need engineering, validation or upstream agreement.

There are no committed completion dates. Priorities may change when upstream WolvenKit changes, a game update exposes a compatibility issue, or a platform-specific security assumption fails.

## Status vocabulary

- **Available / validated** — implemented and exercised in the stated environment with recorded tests.
- **In investigation** — feasibility and constraints are known to some extent; implementation or complete runtime validation is outstanding.
- **Planned** — an intended direction, not yet a committed implementation milestone.
- **Out of current scope** — important to a fuller editor but not part of the present workbench.

A **build pass**, **test pass** and **runtime pass** are distinct claims. Cross-compiling a `.dll` or `.exe` does not prove the native decoder, sandbox and UI can run on that target.

## What works today

**macOS ARM64** is the current validated development environment. The existing workbench provides:

- Original WolvenKit Core/RED4-based archive and CR2W reading.
- Asset Browser for a native Steam installation, with scoped Game / Mods / All Sources views, virtual folders, bounded search and paging. Restart restore from disk cache is accepted on macOS ARM64/APFS for the five verified GUI scenarios. [Asset Browser validation](../../agent-workspace/reports/ASSET_BROWSER_READER_PARITY_VALIDATION.md#worker-performance-parity--stage-1)
- Multiple read-only document views with RED property metadata, reference information and buffer headers.
- A07 Project Workspace on macOS ARM64/APFS, including creation with the upstream project layout, opening and explicit metadata save for `.cpmodproj`, Project Settings, Explorer with supported file operations, and workspace state restore. Windows 10 x64/local NTFS has separate acceptance for its limited Workspace operation set. Linux A07 runtime is **NOT TESTED**. [A07 validation and backlog](../../agent-workspace/reports/PHASE_3A_A07_VALIDATION.md#текущий-статус)
- Recent / Pinned Projects and Legacy Migration in the verified macOS ARM64/APFS scope. Legacy migration includes read-only Preview and explicit Apply. The owner reported a pass for the GUI scenarios exercised. Legacy Apply and individual negative cases retain their automated evidence. [A07 Checkpoint 4 validation](../../agent-workspace/reports/PHASE_3A_A07_VALIDATION.md#checkpoint-4--project-settings-recent-workspace-state-и-legacy-migration)
- Worker-based resource processing using the current macOS `sandbox-exec` policy.
- Managed, native boundary and real-input regression coverage for the documented local corpus.

The separate macOS ARM64 encoder-enabled app bundle exposes initial CR2W and archive
writing through its launcher.

### Phase 3 Modding Pipeline foundation

**macOS ARM64 Encoder IPC v1 — accepted for the validated scope. Phase 3B remains open.**
The bundled Desktop launcher uses a one-shot sandboxed encoder. CR2W and scratch archive
writing passed, and the same read Worker session answered after an encoder crash.
[Validation report](../../agent-workspace/reports/PHASE_3_KRAKEN_ENCODER_IPC_MACOS_VALIDATION.md)

Deferred work includes GUI write and build operations, a format-aware replacement for the
temporary 4 MiB IPC request limit, a dedicated test of the encoder RSS limit, and encoder
support on Windows and Linux. [IPC architecture](architecture/macos-encoder-ipc.md)

### Asset Browser performance

**Stage 1 — ACCEPTED for the physically verified macOS ARM64/APFS scope.**
The owner passed all five GUI scenarios. Disk-cache runtime is **NOT TESTED** and
disabled on Windows and Linux. Windows production Worker remains **BLOCKED**.
See [the acceptance record and limits](architecture/archive-projections.md#stage-1-acceptance-history)
and [platform matrix](building/worker-platforms.md#asset-browser-disk-cache-stage-1).

- **Stage 2 — ACCEPTED on macOS ARM64/APFS in the verified scope.**
  HashService groups initialize independently. A05 skips TweakDB and missing
  extensions and retains NodeRef alias setup. Inspector retains full preparation.
  The read-only image remains a separate experiment. [Stage 2 measurements and limits](architecture/hash-service-performance.md#stage-2-implementation-and-validation)
- **Stage 3 — ACCEPTED on macOS ARM64/APFS for Checkpoints 1–3.** Ready catalogue
  commands run independently of the Worker. Interactive Worker requests take priority
  over queued indexing. Open-document pause stays enabled. [Stage 3 validation](architecture/worker-scheduling.md#stage-3-validation-record)

**A05 Resources Parity — ACCEPTED on macOS ARM64/APFS in the verified scope.**
On 27 November 2026, the owner confirmed **8/8** physical GUI scenarios.
Asset Browser and Inspector use official Resources 2.3.0 SQLite for the
primary dependency results. Local coverage and explicit live lookup remain
available. Windows and Linux A05 runtime validation is open. The open backlog
also includes WPF Reload Mods slot reuse, the existing Inspector regression
and cold-catalogue diagnostic failures, and full-installation search
performance without prepared catalogues.
[Acceptance and open backlog](architecture/relationship-snapshots.md#physical-owner-acceptance-of-resources-parity)

A07 and A08 remain **OPEN** for their uncovered scope. Comparable WPF performance
remains unverified.

## Near-term engineering priorities

### 1. Repository foundation and maintainability

**Status:** Active project preparation; individual claims must be backed by the current build/tests.

Goals:

- Source-only setup with explicit pinned dependencies and helpful missing-input diagnostics.
- An ordinary build that does not require the game or private historical evidence.
- Separate full regression using authorized real archive/corpus inputs.
- Consistent English UI and maintained project-owned documentation.
- Clear repository content and licensing/provenance boundaries.
- A Rider-friendly solution with predictable generated-file and native build behavior.

**Exit criteria:** A new contributor can follow the macOS setup guide, obtain dependencies, build from empty outputs and see precisely which optional checks require game data.

### 2. Cross-platform worker isolation

**Status:** The application uses a shared session contract. macOS and Ubuntu ARM64 have exercised worker backends. Windows x64 has completed W5 diagnostic acceptance. The Windows production launcher remains fail-closed.

- **Linux ARM64:** Ubuntu 26.04 ARM64 has passed headless checks for isolation, whole-tree RSS and cleanup, native decoding and real Core/RED4 reads. A desktop run and other distributions are outside this validation.
- **Windows x64:** On physical Windows 10 x64 build 19045.6456, a Standard AppContainer diagnostic worker used original Core/RED4 and the Windows build of the project Kraken decoder to extract one real compressed resource. Its SHA-256 and CR2W metadata matched macOS for the same Mac-origin archive. Desktop integration and production security acceptance remain separate.
- **macOS ARM64:** The existing deny-default policy and normal shutdown path have passed regression. A worker survived abrupt host exit during testing. That cleanup case remains open.

See the [worker build and validation guide](building/worker-platforms.md) for commands and evidence boundaries.

### 3. Reuse more original application logic

**Status:** Planned incremental work.

The guiding rule is to extract reusable, platform-independent behavior from upstream WPF-dependent ViewModels in **small testable pieces**, rather than copying large ViewModels wholesale.

Candidates include:

- The original advanced asset-search grammar and refinement behavior.
- More complete project file operations, with explicit path/security policy.
- RED property formatting, validation and typed navigation.
- Lazy/on-demand document sessions for large object trees.
- Dependable dependency lookup and navigation using real nonempty references.
- Project change notifications/file watchers with bounded refresh behavior.

**Exit criteria:** Each extracted behavior has a pinned source mapping, focused tests, no accidental WPF dependency in neutral assemblies and a minimal usable presentation path.

## Longer-term work: a genuine editor

These items require independent designs and validation. None should be treated as implied by the existing inspector:

| Capability | Why it is nontrivial |
| --- | --- |
| Safe CR2W writes | Serializer/version/buffer invariants, new-file output, reopen/compare tests and failure recovery |
| Import/export and mod packaging | File conversion, dependency resolution, build rules and preventing writes into game directories |
| Full project workflows | Compatibility with upstream project behavior without WPF-only managers and side effects |
| 3D, texture, material and graph views | Native graphics/image dependencies, editor interaction models and performance |
| Docking and workspace layouts | Replacing WPF-specific docking while preserving familiar workflows |
| Undo/redo and editor state | Durable transaction semantics and explicit save/dirty behavior |
| UI/UX parity with original WolvenKit | Validation across the actual set of editors, dialogs, shortcuts and workflows |
| Broader OS/architecture matrix | Hardware/runtime access, test coverage, signing/packaging and native libraries for each target |

A familiar UI is valuable, but the current sequencing deliberately places **correct reusable logic and platform security** ahead of a large visual rewrite.

## Relationship to upstream

The long-term engineering preference is to **share Core/RED4 and reusable services with the original WolvenKit**, not maintain a wholly separate game-format implementation. Cooperation and eventual upstream integration are possible directions to discuss with maintainers, **not promised outcomes or official release status**.

Changes that would affect upstream contracts should be documented with a source revision, behavior tests and a narrowly scoped rationale. A first-party experimental release would require explicit maintainer agreement, engineering review and the relevant licensing decisions.

## How to help

Potential contributors can start with documentation correctness, focused tests, cross-platform capability probes and independent service extraction. Read [Contributing](../CONTRIBUTING.md), [Architecture](architecture/overview.md) and [Dependencies](dependencies.md) first.

A good milestone is measurable: name the target OS, precise command, expected result, negative controls and what remains unverified. **Do not mark an item complete solely because code exists or an agent reported success.**
