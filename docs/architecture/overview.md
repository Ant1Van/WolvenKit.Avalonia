# Architecture overview

WolvenKit Avalonia is a **separate experimental desktop workbench** that reuses original WolvenKit parsing and metadata facilities while keeping the presentation layer independent of WPF. The current application is primarily an archive/resource inspector and project metadata manager, **not** a complete mod editor.

This guide explains the source modules, data flow, source-reuse boundaries, worker process, current macOS isolation and the limits that future feature work must preserve.

## 1. Design goals

The architecture has several concrete goals:

1. **Reuse existing game-format code.** Core/RED4 and selected original APIs are preferred to independently rewritten parsers and hash algorithms.
2. **Separate behavior from presentation.** The domain/application layers should not depend on Avalonia views or the original WPF application shell.
3. **Keep risky reads out of the GUI.** Archive parsing and native decompression run in a separate worker on the validated macOS backend.
4. **Make permissions and writes explicit.** Resource inspection is read-only; project metadata is written only by explicit commands with path protections.
5. **Bound work and memory.** Archive indexes, IPC frames, documents, recursion and decoder buffers have documented limits.
6. **Be honest about platform support.** A cross-platform-oriented design is not the same thing as a tested Windows/Linux runtime.

## 2. High-level architecture

```text
+---------------------------------------------------------------+
|                     WolvenKit.Desktop                          |
|       Avalonia application, AXAML views, file pickers          |
+------------------------------+--------------------------------+
                               |
                               v
+---------------------------------------------------------------+
|                  WolvenKit.Presentation                        |
|         Workbench/Browser view models and UI state             |
+------------------------------+--------------------------------+
                               |
                               v
+------------------------------+--------------------------------+
|                  WolvenKit.Application                         |
|     ArchiveWorkspace, navigation, WorkerClient, policies       |
+---------------+-----------------------+-----------------------+
                |                       |
                v                       v
       WolvenKit.Contracts       WolvenKit.Projects
       DTOs / IPC models          ProjectStore, paths,
                                 original metadata DTO
                |
                | length-prefixed JSON over worker stdin/stdout
                v
+---------------------------------------------------------------+
|               Separate WolvenKit.Worker process                |
|                                                               |
|  WolvenKit.Adapters --> original Core/RED4 and linked sources  |
|         |                                                     |
|         +-----------> WolvenKit.Codec --> guarded native codec|
+---------------------------------------------------------------+

External, pinned source inputs:
  ../upstream             original WolvenKit Core/RED4 and sources
  ../native-audit/...     Kraken decoder source and SIMDe headers
```

This is a **conceptual dependency/data-flow diagram**, not a claim that every assembly directly references every box it connects to. In particular, `Projects` uses Core for independent filename validation; archive/CR2W parsing is kept in the worker.

## 3. Source modules and responsibilities

| Project | Primary responsibility | Key owned files |
| --- | --- | --- |
| `WolvenKit.Contracts` | Request/response models, catalog/document DTOs, pure path composition | `CatalogModels.cs`, `DocumentModels.cs`, `Models.cs` |
| `WolvenKit.Application` | Archive workspace, multi-archive ownership, document state, search/navigation orchestration, IPC client, policies | `ArchiveWorkspace.cs`, `DocumentNavigation.cs`, `WorkerClient.cs`, `FrameProtocol.cs` |
| `WolvenKit.Projects` | `.cpmodproj` metadata create/open/save, project layout and safe filesystem enumeration | `ProjectStore.cs`, `ProjectPaths.cs`, `ProjectModels.cs` |
| `WolvenKit.Adapters` | Bridges original archive/CR2W readers and reflection into bounded domain results | `ArchiveSession.cs`, `CatalogIndex.cs`, `PropertyProjection.cs` |
| `WolvenKit.Codec` | Selects/loads the project-owned native decoder boundary within the worker | `MacKrakenBackend.cs`, `INativeCodecBackend.cs` |
| `WolvenKit.Worker` | Isolated executable, operation dispatch, archive session lifecycle, serialized response handling | `Program.cs` |
| `WolvenKit.Presentation` | Platform-independent display/view-model state and workbench commands | `WorkbenchViewModel.cs`, `BrowserViewModel.cs`, `FolderNode.cs` |
| `WolvenKit.Desktop` | Avalonia application, windows, AXAML, file pickers, desktop composition | `MainWindow.axaml`, `MainWindow.axaml.cs`, `App.axaml`, `Program.cs` |

The public solution groups these along with test/fixture projects. Source and native generation are managed by the build tooling. See [Development workflow](../development/workflow.md).

### Why separate Projects from archive parsing?

Project metadata and local project directories require a different permission model from opening arbitrary game archives. The project manager can explicitly create directories and write `.cpmodproj` metadata; the archive reader is read-only and runs in the worker. These permissions should not be combined into one general-purpose file service.

### Why keep BrowserViewModel?

The newer workbench uses `WorkbenchViewModel`, while the older `BrowserViewModel` remains useful for compatibility/regression coverage. Its presence does not imply that the application currently has two full editor interfaces. Preserve tests while retiring old facades only through a focused change.

## 4. Source reuse versus owned behavior

The project does **not** compile the original WPF shell or simply convert XAML files. Instead, it builds original Core/RED4 and links/adapts small reusable components where possible.

**From the original WolvenKit implementation:**

- Archive reading, CR2W parsing and RED4 generated types.
- Hash/name lookup and relevant embedded dictionaries.
- Virtual directory structures and `ResourcePath` normalization.
- Reflection metadata, original resource navigation APIs, buffer and reference information.
- The `.cpmodproj` XML contract (`CP77Mod`) and narrowly extracted project state.
- Specific display-path rules adapted from original chunk ViewModel logic.

**Implemented and owned in this repository:**

- Safe project-file policy and explicit metadata lifecycle.
- Archive catalog paging, cache bounds and multi-archive identity.
- Bounded read-only document projections and workspace operations.
- IPC orchestration, worker lifecycle and desktop integration.
- A project-owned native decoding boundary and platform worker launchers.

This division is intentional. Rewriting already validated parsers would create compatibility and maintenance drift. Copying the original large WPF ViewModels directly would import platform-specific services and complex side effects.

For source paths, pinned commits and redistribution questions, see [Dependencies and provenance](../dependencies.md).

## 5. Archive workspace model

### Multiple archives and resource identity

The workbench discovers archives from the selected game installation and can additionally
register up to eight individual archives. Each resource identity includes both its
archive ID and its resource hash. The Asset Browser uses distinct Game, Mods, All Sources
and single-source search scopes.

One active Worker is scoped to its assigned archive. A Worker request for a different
archive terminates the previous session and starts one with the newly selected file.
ArchiveWorkspace serves ready scoped metadata independently of that Worker.

### Catalogs, folders and search

The catalog adapter uses original archive/index and path APIs while exposing paginated results to Application/Presentation. The current search supports name/path/hash and extension filtering. Exact hash search forms include `h:<decimal>` and `hash:<decimal>` as described by the original workbench interface.

The root-type filter is based on **types learned from resources already opened** in this workspace. It is not a complete classification of every unread archive entry.

The catalog is designed to avoid loading CR2W payloads merely to display directory results. Resource payloads are read when a document is opened.

The macOS ARM64/APFS path can restore authenticated metadata snapshots into the existing
CatalogIndex after restart. A restored row grants no archive access. See [archive
projections](archive-projections.md) for lifecycle, validation limits and platform status. See [Stage 3
scheduling](worker-scheduling.md#stage-3-scheduling-contract) for command and Worker lifetime analysis.

## 6. Read-only documents and typed metadata

Opening a resource causes the worker to read/decompress and parse it using the original reader. The worker projects the result into a bounded, typed DTO tree. The GUI displays those DTOs and does not retain arbitrary raw RED4/native objects in its process.

A document exposes information such as:

- Display name/path and root type.
- Property kind (object, array, reference, handle, enum, scalar and limit/error nodes).
- RED type and declaring metadata where available.
- Display paths and reader-navigation paths, which have **different index syntax** and are not interchangeable.
- Reference hashes/paths and buffer/header information where present.
- Explicit read-only capability: **`CanEdit = false`** in the current model.

### Why snapshots have limits

Large RED object graphs can contain deep recursion, huge arrays or buffers. The projection therefore caps depth, node count and scalar text; search/navigate applies to **the projected snapshot**, not to an unlimited logical file.

A truncated snapshot must **not** be used as the entire source of truth for a future serializer. Safe CR2W writes require a separate original-backed document session, serializer/version/buffer rules and a write-to-new-file/reopen/compare validation strategy.

### Dependencies are not always resolved paths

Original resource APIs can report reference slots whose hash is zero/unset. The UI distinguishes these slots from actual nonzero dependency references. For example, the previously tested `worldStreamingSector` fixture had 19 unset slots and no resolved nonzero dependency entries. This observation does **not** demonstrate successful navigation to a real external dependency.

## 7. Worker process and IPC

### Process responsibility

`WorkerClient` lives in Application; the actual archive reader, decoder and resource data processing live in a separate `WolvenKit.Worker` process. This provides a place to constrain risky operations and recover from reader/native failures without loading those components into the desktop GUI.

The original WolvenKit archive API accepts file paths and uses file mapping in some paths; this matters for future OS sandbox designs. A simple inherited file handle does **not** automatically make path-based archive operations compatible with Windows AppContainer.

### Wire format

The current protocol is **length-prefixed JSON**:

```text
4-byte little-endian frame length | JSON payload bytes
```

Frames are capped at **16 MiB**. Worker `stdout` contains only framed protocol data. Diagnostics and logs belong on `stderr`, which is collected within a bounded amount. Putting a human-readable log line on stdout can corrupt the protocol.

Requests include archive open/query/read operations. Application validates request/response bounds and serializes access to the active worker. Errors are returned through the defined IPC/result boundary rather than uncontrolled text in the GUI.

### Lifecycle and failure handling

Application calls a platform-neutral launcher and owns its returned worker session. The session owns IPC streams, bounded diagnostics, process identity and teardown. Application serializes requests, includes startup in the operation deadline and samples aggregate RSS while a request is active. Cancellation, timeout, release and graceful application shutdown tear down the active session. Failure to establish the sandbox or account for the process tree fails the request.

## 8. Platform sandboxes

### macOS ARM64

The validated macOS ARM64 path uses `/usr/bin/sandbox-exec` and a deny-default profile. It permits the chosen archive as a read input and the necessary trusted worker/runtime/system access. Filesystem writes and network access are denied by the current policy.

Important qualifications:

- The policy includes selected broader system metadata/runtime permissions. It is not a proof that the process has literally only one readable path in the whole operating system.
- The sandbox requires trusted deployment directories. If secrets or an unrelated archive are placed inside an allowlisted runtime directory, that placement weakens the intended isolation.
- A soft memory watchdog does not impose a hard kernel memory quota.
- A read-only sandbox does not prove the decoder is free from memory safety bugs.
- The abrupt host-exit probe observed a surviving worker. The probe terminated its own worker after recording the result. The unchanged policy also prevented creation of a descendant for the descendant-accounting test.

### Ubuntu ARM64

The Linux bridge opens the selected archive read-only with `openat2` and rejects symlinks. It starts Bubblewrap with stdio, one bootstrap status FD and one selected archive FD. Bubblewrap mounts the selected inode at `/input/selected.archive`. The original reader still opens a path inside the sandbox. The trusted worker and .NET deployment directories and individual system libraries are mounted read-only. The policy creates private namespaces, clears inherited environment variables and denies nested user namespaces.

The launcher verifies the namespace init and identifies the actual managed worker using the host PID, process start time, executable and namespace membership. The RSS watchdog adds resident memory across the sandbox tree, conservatively counting shared pages in each process. It is a periodic limit check. Linux terminates the namespace init and supervisor with pidfds and waits for teardown. The Ubuntu VM probe also verified that the worker tree terminated after abrupt host exit.

### Windows x64

**W3 Diagnostic Prototype — COMPLETED.** The Phase 2.5 harness exercised Standard AppContainer on physical Windows 10 x64 build 19045.6456 with a dedicated package SID, zero additional capabilities, a detached process, an owned Job with kill-on-close and resource limits, allowlisted IPC handles, and minimal file grants. Its synthetic tests covered .NET startup, uncompressed Core/RED4 parsing, file and IPC controls, and cleanup after cancellation, timeout, broker exit, and a native fault. Both UNC and local runs recorded 23 PASS, 0 FAIL, and 20 BLOCKED for the candidate. The production launcher returns `UnsupportedPlatform` before starting a worker. Production archive access and Windows native decoding remain pending.

The diagnostic scope accepts residual read access when an existing ACL grants `ALL APPLICATION PACKAGES` and the other Windows access checks permit the operation. App-owned private data must remain private. The broker must grant only the access required for selected files and keep file operations tied to explicit user selection. It must validate file identity and reject reparse points and alternate data streams. Shared resources may remain readable under their existing ACLs. Review this exposure again for the production file broker and before accepting third-party archives.

Before enabling a production worker, `WINDOWS_NETWORK_ISOLATION_VERIFICATION` requires evidence from the actual launch configuration. Check the effective capabilities and loopback exceptions, use controlled positive network tests, and attribute denials to the applicable WFP policy or equivalent enforcement evidence. The diagnostic network results establish observed restrictions on the tested paths. Full production network isolation remains unverified.

## 9. Native decoder and memory boundary

The current ARM64 codec uses decoder-only source derived from a pinned Kraken candidate and a project-owned C++ wrapper. The wrapper is intended to protect against known decoder write behavior beyond a *logical* output length by using padded/guarded buffers, checked sizes and controlled copy-out.

The original Core/RED4 managed parsing remains intact. The codec is loaded only in the worker. The codec factory uses a Mach-O ARM64 library on macOS and an ARM64 ELF library on Linux. The Windows codec remains unsupported.

Native tests, ASan and repeated decoding provide measured coverage for selected inputs, not a general proof against every malformed resource. The [Dependencies](../dependencies.md) guide also documents licensing/provenance review requirements for the generated source.

## 10. Resource budgets

The following are the documented limits of the current Phase 2 workbench. They are limits on accepted work; hitting one can reject a legitimate file. Implementation changes must check the actual constants/tests before updating documentation.

| Area | Documented limit |
| --- | --- |
| Registered archives | 8 |
| Active archive workers | 1 |
| Catalog page result size | Up to 200 entries |
| Catalog retained cache | 12 pages / 8 MiB serialized |
| Open document snapshots | 8 documents / 24 MiB serialized |
| Learned root-type hints | 1,024 |
| Retained folder nodes | 4,096 |
| Property projection | 4,096 logical nodes; depth 24; scalar display text 512 characters |
| IPC frame | 16 MiB |
| Individual compressed native input segment | 32 MiB |
| Native decoded output staging | 256 MiB |
| Extracted resource | 64 MiB |
| Archive index | 256 MiB / 100,000 entries |
| Managed worker heap setting | 768 MiB |
| Soft worker RSS watchdog | 2 GiB, checked approximately every 100 ms |
| Operation timeout | 45 seconds in the current pipeline |
| Project XML metadata | 1 MiB |

A configured heap target and a sampled RSS watchdog are **not** equivalent to absolute hard limits on all memory or address space. Future platform implementations must verify what process the watchdog actually observes; observing a small launcher/supervisor instead of the real worker would be incorrect.

## 11. Project metadata and filesystem writes

A `.cpmodproj` is managed using original WolvenKit-compatible serialization. The current project subsystem supports creating a project, opening existing metadata (including selected legacy layout behavior), browsing local project directories and explicitly saving metadata.

Safeguards include:

- Portable name/path checks and rejection of traversal/absolute/unsafe paths.
- Protection for the game installation, selected archives and known source/dependency roots.
- Symlink/reparse restrictions on relevant project paths.
- XML size and parser restrictions, including disabled external entity resolution.
- Temporary-file/replace behavior and optimistic detection of external metadata changes.
- Preservation of unknown XML elements/attributes where supported.

The optimistic check is **not** a formal atomic compare-and-swap against arbitrary concurrent writers. No method in this subsystem permits silently editing game archive contents or installing mods.

## 12. Tests and evidence

The test suite combines:

- Managed unit/integration tests for contracts, projects, workspace, navigation and error handling.
- Worker/process fixtures for failure, timeout, cancellation and isolation behavior.
- Native boundary tests and selected ASan corpus regression.
- macOS GUI smoke testing, including multiple archives/documents and project metadata round trips.

A previously recorded macOS Phase 2 run reported **52/52 managed tests** and native corpus coverage of **1,025 segments**, but new code changes require **fresh runs**. The current public source repository deliberately excludes private historical logs, game archives and machine-specific snapshots.

Use [Development workflow](../development/workflow.md) to rerun checks. Distinguish *build*, *test* and *runtime* evidence, and identify blocked tests instead of reporting a general pass.

## 13. Extending the architecture

### Adding an application feature

1. Identify the original upstream behavior/API if it already exists.
2. Put domain rules and testable orchestration in neutral Contracts/Application/Projects as appropriate.
3. Keep raw archive reads, RED4 parsing and native decoding inside the worker.
4. Return bounded typed data rather than native pointers or open-ended raw object graphs to the GUI.
5. Bind a small Avalonia presentation surface only after the underlying behavior is validated.
6. Add focused tests and update affected contributor documentation.

### Adding or changing a platform backend

1. Define what files, runtime resources and IPC channels the worker actually needs.
2. Select a real OS sandbox strategy; ordinary child-process creation is insufficient.
3. Demonstrate positive and negative file/network controls and fail-closed startup.
4. Measure the actual worker and descendants, not just a lightweight supervisor.
5. Build and exercise the native decoder for that OS/architecture.
6. Run original Core/RED4/HashService and resource regression on real approved inputs.
7. Only then declare a platform runtime pass and document exact limitations.

For platform commands and scope, see the [worker build and validation guide](../building/worker-platforms.md).

## 14. Known limitations and future direction

The current application is intentionally **read-only for game resources**, lacks the original editor suite and does not reproduce the full WPF UI/UX. Linux validation covers the headless worker on Ubuntu 26.04 ARM64. Windows runtime remains unverified. macOS retains the abrupt host-exit cleanup gap and native-code risk.

The longer-term direction favors sharing upstream Core/RED4 and progressively extracting reusable services, with eventual UI parity considered separately. Such work can make future upstream collaboration easier, but no first-party integration or release is guaranteed.

Related reading:

- [README](../../README.md) — current feature and platform status.
- [Dependencies and provenance](../dependencies.md) — exact source reuse and licensing questions.
- [Development workflow](../development/workflow.md) — test commands, builds and evidence.
- [Contributing](../../CONTRIBUTING.md) — ownership, style, safe changes and reviews.
- [Roadmap](../roadmap.md) — proposed next engineering areas.
