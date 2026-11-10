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
- Local archive catalogs, virtual folder browsing and bounded search/paging.
- Multiple read-only document views with RED property metadata, reference information and buffer headers.
- Creation/opening and explicit metadata save for `.cpmodproj` projects.
- Worker-based resource processing using the current macOS `sandbox-exec` policy.
- Managed, native boundary and real-input regression coverage for the documented local corpus.

This is an inspector/workbench rather than a replacement for the full original WolvenKit editor. Project metadata save does not enable CR2W editing, mod packaging or mod installation.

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

**Status:** Investigated; implementation plan has been prepared but is not an implemented feature.

The current launch boundary is macOS-specific. A future shared session/lifecycle contract may support platform-specific sandboxes while keeping worker IPC and application services independent of the OS.

- **Linux ARM64:** Investigate and validate a Bubblewrap policy, minimal mounts, file descriptor grants, true worker memory accounting and whole-process-tree cleanup. Build/test the decoder as Linux ARM64 ELF, not a renamed macOS library.
- **Windows x64:** Design and validate a process isolation strategy using an appropriate Windows security model. The upstream archive API opens files by path/memory-map; simple read-only handle inheritance is not yet a complete solution.
- **macOS ARM64:** Retain working behavior and rerun security/regression tests after launcher refactoring.

**Exit criteria:** Selected-file read succeeds, unrelated file/write/network probes fail in the actual sandbox, timeouts/cleanup work, native decoding and Core/RED4 reads pass platform-specific tests, and missing sandbox prerequisites fail closed.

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
