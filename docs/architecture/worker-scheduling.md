# Stage 3 Worker Scheduling

**ACCEPTED on macOS ARM64/APFS.** The owner passed all five physical GUI
scenarios for Checkpoints 1–3. Checkpoint 4 is an experiment. Production retains the open-document
pause. The UPSTREAM-FIRST comparison and original profiles below describe the accepted
Stage 2 baseline.
[Stage 2 validation](hash-service-performance.md#stage-2-implementation-and-validation) ·
[Platform matrix](../building/worker-platforms.md) · [Roadmap](../roadmap.md#asset-browser-performance)

## UPSTREAM-FIRST comparison

Pinned upstream is c6065b22f70cb0a53913f5440d112ab1b7dd00a4.

| Behavior | Pinned WPF | Avalonia Stage 2 baseline |
| --- | --- | --- |
| Archive lifetime and initialization | Singleton AppArchiveManager and HashServiceExt. Deferred dictionary loading and background ArchiveManagerLoader populate archives, cache by path and build a Game root. | ArchiveWorkspace persists metadata through Stage 1. One sandbox Worker may open one archive, and switching it discards that process's dictionary and Reader state. |
| Explicit CR2W open | Asset Browser OpenFileOnly passes the selected FileEntry to OpenRedFileAsync. It extracts into a stream, calls OpenStream and the RED4 parser, constructs a document ViewModel and activates it. Depot-path open first reuses an existing document if available and otherwise resolves through ArchiveManager. | Desktop opens a WorkspaceResource, validates source identity and asks Worker to parse. A03 holds local snapshots and reactivates them without reopening payloads. |
| Find Uses | WolvenKit Resources plugin supplies SQLite RedDBContext. Query selects Uses for the selected archive name, source kind and resource hash. It maps relationship hashes into already loaded file lists. | Inspector has exact document origin and reads its imports live. Textual used_by can resolve an origin across source precedence and then reads imports. |
| Find Using | Plugin SQL finds rows with incoming Uses links and joins results to loaded archive files. No archive-wide payload scan per button press. | A05 builds bounded reverse indexes on demand from actual CR2W imports and buffers, with explicit incomplete coverage. No plugin relationship data is deployed. |
| Commands, cancellation and tree | Search uses a dedicated CTS and Task.Run over loaded archive entries, then applies results and groups by hash. The dependency buttons use separate async database queries and progress flags. This code supplies no evidence of a shared priority arbiter. | A global foreground Run cancels background indexing. Ready folder navigation already uses a cached snapshot. Availability is published in batches, and the desktop attempts to restore the scroll anchor. |

[WPF registration](../../../upstream/WolvenKit/GenericHost.cs#L67) ·
[Archive loader](../../../upstream/WolvenKit.App/Services/ArchiveManagerLoader.cs#L51) ·
[Path cache](../../../upstream/WolvenKit.Modkit/Managers/ArchiveManager.cs#L225) ·
[Game root](../../../upstream/WolvenKit.App/Services/AppArchiveManager.cs#L83) ·
[Open command](../../../upstream/WolvenKit.App/ViewModels/Tools/AssetBrowserViewModel.cs#L594) ·
[Extract and parse](../../../upstream/WolvenKit.App/ViewModels/Shell/AppViewModel.cs#L1772) ·
[Depot-path activation](../../../upstream/WolvenKit.App/ViewModels/Shell/AppViewModel.cs#L1856) ·
[Find Using](../../../upstream/WolvenKit.App/ViewModels/Tools/AssetBrowserViewModel.cs#L302) ·
[Find Uses](../../../upstream/WolvenKit.App/ViewModels/Tools/AssetBrowserViewModel.cs#L360) ·
[SQLite schema](../../../upstream/WolvenKit.Common/Model/Database/RedDBContext.cs#L20) ·
[Search cancellation](../../../upstream/WolvenKit.App/ViewModels/Tools/AssetBrowserViewModel.cs#L763) ·
[Filter order](../../../upstream/WolvenKit.App/ViewModels/Tools/AssetBrowserViewModel.cs#L1100)

## Stage 2 component graph and baseline call chains

```text
Avalonia command
  -> WorkbenchViewModel.Run (foreground CTS / IsBusy, currently cancels catalogue CTS)
     -> ArchiveWorkspace gate (source/document validation, installation and scan state)
        -> Stage 1 CatalogView / CatalogIndex (metadata, no payload dependency graph)
        -> WorkerClient gate (one live session, generation, stop/start)
           -> platform launcher / one-file sandbox -> ArchiveSession
              -> preflight / dictionary preparation / CR2WReader or dependency scan
           <- bounded framed IPC -> A03 local snapshot and ViewModel notifications
  -> layout and property row realization

Background index -> archive-by-archive Workspace gate -> same WorkerClient or disk restore
Folder expansion -> published CatalogView -> batched updates + selection/scroll anchor
```

OpenResourceSelectionAsync calls OpenResourceAsync. Workspace checks the registry
and held file identity for restored rows, reuses Ready local content or asks
Worker. OpenForDocument performs archive preflight plus full dictionary setup.
OpenDocument parses payload and projects its first page. Workspace checks source
and generation again, assigns the local snapshot and notifies Desktop. The remote
ID belongs to the Worker generation. A visible local snapshot may survive a switch.
Opening an unloaded property page or searching can rehydrate its remote document,
including rebinding by saved ancestry. No old RemoteId can address the new Worker.
[Desktop command](../../src/WolvenKit.Desktop/MainWindow.ArchivePresentation.cs#L101) ·
[ViewModel open and tab](../../src/WolvenKit.Presentation/WorkbenchViewModel.cs#L385) ·
[Workspace open](../../src/WolvenKit.Application/ArchiveWorkspace.cs#L255) ·
[Remote rehydrate](../../src/WolvenKit.Application/ArchiveWorkspace.cs#L470) ·
[IPC lifecycle](../../src/WolvenKit.Application/WorkerClient.cs#L94) ·
[Reader and projection](../../src/WolvenKit.Adapters/ArchiveSession.cs#L172)

### Profile 1 · Cold and warm Inspector

Physical ARM64 Mac, macOS 27.0, native Steam installation, immutable Stage 2
Desktop and sandbox Worker. A temporary .NET startup hook called the actual
Desktop selection handler on the live Avalonia dispatcher for resource opens.
Tab switch used the same ViewModel command as Desktop. It created no OS input
events. The settings and Stage 1 authenticated cache were isolated from owner
settings. Cold refers to a new Worker after catalogue restore. OS file pages were
left in their ordinary state. Each GUI duration is a single diagnostic sample.
The start is the managed command enqueue, so human input, AppKit delivery, and
physical compositor presentation are outside the measurement. The second
animation callback checked an effectively visible property-row container.

| Route | Command enqueue to model return | To Avalonia callback with visible row | Worker starts |
| --- | ---: | ---: | ---: |
| Herrera fx_cutout.mesh, fresh Worker, 32 first-page properties | 3,228.92 ms | 3,270.22 ms | 1 |
| New xbm document in same archive and Worker | 23.13 ms | 36.77 ms | 0 |
| Switch from xbm tab to saved mesh snapshot | 5.94 ms | 41.80 ms | 0 |
| Open the already retained mesh | 6.74 ms | 14.74 ms | 0 |
| Close mesh while xbm stays open, then read mesh again in same Worker | 11.30 ms | 41.71 ms | 0 |

Cold trace boundaries: dispatcher **4.07 ms**, dispatch to Workspace Loading
**2.86 ms** including uncontended Workspace gate and identity checks, Loading to
supervised launch returned **27.11 ms**, launch to request written **16.86 ms**
including client bookkeeping and IPC write, sent to Ready notification **3,174.01
ms**, Ready to model return **4.01 ms**, then **41.30 ms** to the callback with
realized properties. No old Worker was running in this sample. Startup of the
supervisor and grant verification are inside the launch interval. Worker runtime
startup, preflight, HashService, parsing, projection, response reads/JSON, and
post-response checks are inside or overlap the request-to-ready interval.
The trace does not isolate pipe transfer time or the launcher's native sub-stages.

An independent headless probe of the same packaged Reader and same mesh measured
first codec activation at 617 ms, structural archive open after codec at 88 ms,
full HashService at 2,074 ms, isolated extraction/segment decompression at 1.11 ms
for the 7,394-byte stream, and fresh Parse + summary + root page at 718 ms.
The latter includes another extraction and Reader initialization. A separate DTO
serialization round trip took 4.97 ms write and 5.07 ms read for a 12,485-byte
response body. These component samples are from a different process and overlap
by design. Do not add them to the GUI trace or subtract them to assign an exact
unmeasured interval. The real Worker median for the same cold mesh in Stage 2
was 3.074 s. The owner observed roughly five seconds in normal GUI use. That
observation remains distinct from the instrumented sample.

### Profile 2 · Dependency commands

[Desktop actions](../../src/WolvenKit.Desktop/MainWindow.axaml.cs#L300) ·
[Document and query scopes](../../src/WolvenKit.Application/ArchiveWorkspace.Dependencies.cs#L13) ·
[Live source resolution](../../src/WolvenKit.Application/ArchiveWorkspace.cs#L167) ·
[Worker dependency limits](../../src/WolvenKit.Adapters/ArchiveSession.cs#L301)

| Route on accepted Stage 2 | Result | Measured latency and launches |
| --- | --- | --- |
| Inspector Find Uses on a ready Herrera mesh | Uses the document's registered archive+hash directly, then one ReadDependencies on its already active Worker. | 89.61 ms to model, 99.84 ms to frame callback, zero launches. |
| Inspector Find Using, same selection | Reverse scan follows connected-source order. First seven installed mod archives consumed the scan window. Coverage remains Partial. | 18.228 s to model, 18.241 s to frame callback, seven launches. |
| Single-archive textual using: fixture, empty in-memory Workspace without disk store | Mainmenu reverse index and that archive's catalogue. One nonzero matching row, Partial. | 2.505 s, one launch, 11,430 response bytes. |
| Single-archive textual used_by: Mainmenu fixture, empty in-memory Workspace without disk store | Origin search visited ten mod archives, then ep1_1_nightcity, ep1_1_nightcity_gi, ep1_1_nightcity_terrain and ep1_2_gamedata. First matching source was ep1_2_gamedata. ReadDependencies reused its Worker. Mainmenu then opened for the scoped output filter. One matching row, Partial. | 9.870 s, **15 launches**, 14,146,918 response bytes. Independently reproduced prior 10.077 s / 15-launch Stage 2 result. |

The single-archive text route currently applies the archive ID to output scope
but calls ResolveCoreAsync without that scope for the used_by operand. An
explicit Inspector document passes its own key and bypasses this prefix scan.
Scoped Game/Mods/All Sources text passes its ordered source list to source
resolution. A missing or restored projection can require a live lookup for
payload decisions. With the disk store present the live fallback can use
QueryArchive, which still builds the Worker catalogue for a fresh archive.
The observed 15 launches trace used ReadCatalogProjection because the headless
probe omitted the store. It proves a real case, not a fixed per-query count.
Path-form operands can also incur a separate Worker for HashDependencyOperand.

CatalogIndex holds row hash, name, size, extension, and classification
uncertainty. It can filter returned dependency hashes and describe candidate
origins within the current scope. Responding with a complete CR2W dependency
graph requires data it does not contain. Stage 1 restored metadata cannot be
the authority for choosing a live winner or proving that an earlier source
lacks a hash.

A05 already caches up to eight reverse indexes by archive ID and current stamp.
The import list isn't similarly reused by this route. Each Worker reverse index
has a four-second scan window after preparation, plus resource/edge limits and
8 MiB per-resource / 64 MiB aggregate input bounds. The outer limit checks
16 s and eight archives between requests, so one admitted request can end
after 16 s. Skipped resources, failed reads and unvisited archives must keep
coverage Partial. Scope changes must recompute the merge and precedence. A cached
complete per-archive result cannot imply installation-wide coverage. A partial
cache entry must retain its original floor, limits and retry semantics.

Potential **separate A05 work** includes verified explicit origins for text
queries, single-archive exact-hash lookup that avoids building an entire fresh
Worker catalogue, and bounded validated import/index reuse keyed by archive
identity, version and query format. Cached filters/negative answers require
appropriate live evidence. Importing the upstream plugin database would need a
separate compatibility and provenance decision. None of these is implied by
scheduling or authorized by this proposal.

### Profile 3 · Foreground and background

A second live diagnostic run used a new profile and no saved projections.
Request-send markers show when the in-flight background archive was active.
The diagnostic invoked the existing command path and did not inject a native
pointer or keyboard event.

| Observed operation | Result |
| --- | --- |
| Folder expansion during in-flight background send | 5.64 ms and no new Workers. Already reads published metadata independently. |
| Search for an already visible hash during partial coverage | 4.234 s. Foreground search canceled the background request for ep1_1_nightcity_gi, relaunched it and opened seven more sources seeking additional scope coverage. A visible match does not imply the full query was metadata-only. |
| Open mesh while background reads lang_en_voice | 3.004 s to model. Old Worker stopped. The next document started a Worker with its own archive. Workspace Loading appeared 11.81 ms after invocation, sandbox launch completed 26.76 ms after invocation. |
| Last document closed | Local model ready in 6.90 ms. The first resumed background request was written after 305.41 ms, reopening the canceled lang_en_voice source. No prospect of recovery of its unfinished projection is assumed. |

Run currently cancels catalogue work for all foreground commands that enter it,
including actions that only activate an A03 snapshot. Warm directory reads bypass
the Workspace gate, but the general scope query uses the gate and can fill cold
coverage itself. The background gate is held across an entire archive projection,
including multiple frames and cache save. The WorkerClient gate serializes the
stream. Cancellation mid-frame stops the Worker to avoid response misassociation.
An archive can be opened twice after interruption without corrupting the projection.
Repetition consumes startup and dictionary time and can starve scans under frequent
commands. Explicit Cancel sets autoIndex false if no foreground operation owns it.
Normal restart has a 250 ms delay, and an open document blocks background starts
even when only its local snapshot is in use. The Asset Browser uses batched folder
refresh with a 350 ms delay and restores the visible anchor when scroll intent and
node identity survive.

[Foreground Run](../../src/WolvenKit.Presentation/WorkbenchViewModel.cs#L683) ·
[Background and Cancel](../../src/WolvenKit.Presentation/WorkbenchViewModel.CatalogIndexing.cs#L21) ·
[Archive boundary and generation](../../src/WolvenKit.Application/ArchiveWorkspace.Catalog.cs#L185) ·
[Scoped query bounds](../../src/WolvenKit.Application/ArchiveWorkspace.AssetBrowser.cs#L33) ·
[Folder batching](../../src/WolvenKit.Presentation/WorkbenchViewModel.ArchiveFolders.cs#L188) ·
[Scroll anchor](../../src/WolvenKit.Desktop/MainWindow.ArchivePresentation.cs#L43)

## Decision options and scope

| Option | Advantage | Cost and limit |
| --- | --- | --- |
| Keep current global cancellation | Smallest change, current safety established | Ready work can abort unrelated scan. Open tabs block scans. |
| Classify work, promote foreground only when it needs Worker, keep tab pause initially | Protects warm navigation and existing document semantics. Reduces repeat archive reads without semantic changes to A05 or Reader. | Needs readiness and partial coverage rules, a small arbiter and version-safe publication. Open-tab pause remains until measured separately. |
| Always finish a background archive before opening | Low restart churn | A long archive blocks the interactive request; conflicts with the measured priority goal. A bounded well-defined boundary is preferable. |
| Continue background with open tabs using A03 snapshots and a single Worker | Potentially improves progress on read-only tabs | Switching expires RemoteId and can make the next property page or search cold. Requires measured rehydrate behavior and a separate go/no-go checkpoint. |
| Faster HashService/Reader or upstream-like dependency data | Addresses intrinsic cold open or relationship costs | Separate architecture, data provenance, benchmarks and approval. No WPF equivalence claim. |

**Recommended:** classify metadata-only work, ready local document work,
Worker-dependent foreground work, and queued background work. Keep the existing
WorkerClient and ArchiveWorkspace as owners. Use a narrow scheduler inside
Application only for operations requiring a Worker reservation. Replace the
ViewModel's unconditional cancellation with explicit intent. Initially retain
the tab pause. Prefer completion at a verified archive/frame boundary where
it has bounded cost. For urgent different-archive work, preempt the active
background reservation with the existing cancellation and process-cleanup path.
Wait for cleanup before another grant. Same-archive work may reuse the session
after a completed exchange. A canceled response cannot be reattached to it.

Ready queries need a stable, bounded view with honest Partial. Querying a
published snapshot concurrently with other searches needs to account for
CatalogIndex's mutable previous-query cache. Reuse its predicates with stateless
or explicitly synchronized search. Leave catalogue publication and generations
under Workspace control. Resume without re-reading committed projections after
short idle gaps. Ready input must not reset progress. A continuous stream of
Worker-dependent actions can consume the entire one-Worker capacity. Define
progress at eligible safe gaps and expose Busy/Paused/Partial under exhaustion.
Do not obtain fairness by creating a second Worker or delaying a foreground
operation indefinitely.

The scheduler targets **avoidable waiting, churn, and blocked navigation**.
Cold Inspector's full dictionary and Reader startup still dominate first render
in the uncontended sample. The 15-worker prefix lookup and A05 reverse scan
require distinct optimization. Reducing scheduler overhead alone cannot
produce upstream database latency.

## Approved implementation checkpoints

1. **Reproduce and instrument.** Add opt-in, bounded timestamps at command
   dispatch, Workspace lock/reservation acquire, Worker start/stop and IPC,
   ready document, and committed layout. Distinguish invocation queue, grant
   setup and Reader time. Record archive IDs/stamps and generations rather
   than page contents. Re-run only the focused baselines.
2. **Separate host reads.** Make ready search, folder browse, local tab
   activation and retained document reopen independent of background
   cancellation. Resolve ready-versus-cold and scope before requesting Worker.
   Publish Partial and let continuation enqueue actual cold work. Test
   concurrent filters and cancellation against a versioned snapshot.
3. **Arbitrate Worker requests.** Bound the queue, cancel stale foreground and
   blocked background at defined boundaries, and check cleanup and one
   launch per required miss. Keep user Cancel distinct from foreground
   preemption. Preserve Rescan/Change Installation generations and valid
   same-archive re-use. Leave open-tab pause active for this checkpoint.
4. **Evaluate open-tab scheduling separately.** With one Worker, deliberately
   switch away from a tab while its property tree is expanded, then request
   a late page and A04 search. Compare pause vs bounded resume. Preserve the
   controlled pause if rehydrate latency, correctness or starvation worsens.
   Gate repeated ready input and genuinely Worker-dependent saturation separately.
5. **Verify GUI and safeguards.** Preserve batched tree publication, anchor,
   scope precedence, current selection and documents. Compare repeated
   physical ARM64 observations with accepted Stage 2. Record native timing
   if available and attribute layout callbacks independently. Prepare one
   macOS ARM64 acceptance build only after implementation approval.

### Acceptance and negative cases

- On unchanged Game/Mods/All Sources ready data, metadata-only operations and
  local tab switches trigger **zero** Worker launches and cancel **zero**
  in-flight scans. Once the same fixture has complete coverage, unchanged
  Rescan opens **zero** Workers. Check 69/69 cold and authenticated warm restore.
- Drive scripted interleaving through fake Worker gates plus real Mac Worker.
  The interactive open runs before a later archive starts and never waits
  behind the whole scan. In a fixed burst of ready operations, completed
  archive count advances and no published archive is indexed again.
  Compare real exact-trace timing and restart counts, with paired medians and
  maxima. Evaluate p95 only with enough samples. No cold speedup claim for
  Reader unless repeatable at equivalent fixtures.
- Cancel during request write, response read, before publication, and across
  source change. No orphan response, stale tree or false Complete. Prove
  explicit Cancel blocks automatic restart while foreground interruption
  leaves a staged continuation. Exercise worker failure, timeout, denied
  grant, same-path replacement, lost archive and a malicious cache entry.
- Open two CR2W tabs, switch archives, then send a stale RemoteId or page
  against old tree/installation generation. Preserve visible A03 snapshots.
  Rehydrate a valid page by current ancestry, preserve memory bounds, keep
  selection/anchor during catalogue bursts, and ensure later user scroll
  intent wins. Modal project/A06/A07 paths stay outside Worker scheduling.
- Recheck A05 equivalence for explicit document and text separately, including
  scope changes, identical hash with multiple origins, partial reverse
  coverage and Cancel/Retry. No relationship or provenance changes as a side
  effect of scheduling.

## Security, platforms and evidence

Keep one active archive grant, fail-closed launchers and old-Worker cleanup before
any new grant, the 2 GiB process-tree cap and 16 MiB IPC frame maximum. Preserve
source identity, authentication, checked installation/operation generation, and
A03 lifetime. macOS ARM64/APFS is the only measured Stage 3 baseline. Windows and
Linux Stage 3 runtime are NOT TESTED, disk cache stays disabled, and Windows
production Worker remains BLOCKED. Prior platform diagnostic scopes stand.
No equivalent WPF timing is available. A07 and A08 remain open as recorded.

Local raw traces and diagnostic hook are under
`artifacts/phase3a/worker-scheduling-stage3-analysis/`. The hook targets the
accepted Desktop with an isolated profiling settings directory and logs its
command boundaries. It neither modifies the bundle nor starts the GUI Test Lab.
The Reader and A05 probes use the accepted package and read-only game inputs.
[Stage 1 cache trust](archive-projections.md#snapshot-format-and-security) ·
[Worker memory policy](../../src/WolvenKit.Application/WorkerPolicy.cs#L3) ·
[IPC cap](../../src/WolvenKit.Application/FrameProtocol.cs#L7)

## Stage 3 scheduling contract

```text
Avalonia command → WorkbenchViewModel
  Ready search / folder → published CatalogView → CatalogIndex
  Retained document / tab → Workspace gate → existing A03 snapshot
  Unchanged Rescan → discovery and source-version comparison → same view
  Cold continuation / new document → foreground reservation → Workspace gate
  Background → one archive at a time → Workspace gate
      Disk-cache hit → validate and publish CatalogIndex
      Cache miss → preemptible projection reads → existing WorkerClient
                  → cleanup and one archive grant → ArchiveSession
      Publish only a finished and current projection
```

| Operation | Admission and effect |
| --- | --- |
| Ready search and folders | Use an immutable source snapshot and the existing query rules. Concurrent filters keep their own result and atomically publish the optional previous-query cache. Results are checked against installation version and source stamps. Scoped search stops at the first unavailable source in precedence order. A user can Continue to read missing sources. Incomplete coverage stays visible. |
| Retained document and tab selection | Use the current A03 snapshot and check source version. No reservation or Worker launch is needed while the document is Ready. A later remote page or property search can rehydrate through the normal generation check. |
| Unchanged Rescan | Discovery compares path, archive version, order, source kind and warnings. Existing tree, results, projection and document selection remain in place. It resets the mutable continuation state so failed sources can be retried. A changed discovery result admits an installation update as foreground work and advances the committed version. |
| Worker work | The Workspace admits up to eight foreground reservations. Background releases the Workspace gate after each archive. Foreground can preempt a different archive's in-flight projection IPC. Same-archive foreground yields at the response boundary and can reuse the session. A disk-cache read or publication already in progress finishes before the next reservation. |
| Preemption and progress | An internal preemption token applies to unpublished projection reads. An interrupted archive can be retried once per indexing invocation. A second interruption of the same archive produces Partial and offers Rescan. Previously published projections are reused. A newly opened resource retains the existing pause and indexing resumes after the last document closes. |
| User Cancel | Cancel targets the active user command, or the background scan when no command is active. Explicit cancellation of background indexing disables automatic restart until Rescan. WorkerClient observes the same IPC cancellation and cleanup rules on all platforms. |

The foreground reservations share the existing Workspace and WorkerClient gates.
WorkerClient completes teardown before a new grant. A cleanup failure latches the client closed to further grants. Restart the application to retry. A response uses its session
and generation, and cancelled IPC cannot be reused for a subsequent request.
The authenticated cache and archive validation still apply. The stage adds no
Worker pool, grants, dependency cache or payload trust in the Desktop.

The desktop can enable the bounded trace with `WK_ASSET_BROWSER_PROFILE=1`.
It records command dispatch, Workspace and Worker gate waits, launch and cleanup,
IPC frame lengths, Reader substeps for OpenDocument, Ready and the Avalonia
frame callback. The request's optional Profile bit and the response's six timing
numbers are omitted with profiling disabled. The frame format and 16 MiB cap
are unchanged. None of the measurements report actual compositor presentation.

[Workspace reservation](../../src/WolvenKit.Application/ArchiveWorkspace.Scheduling.cs) ·
[Ready search](../../src/WolvenKit.Application/ArchiveWorkspace.AssetBrowser.cs) ·
[Projection publication](../../src/WolvenKit.Application/ArchiveWorkspace.Catalog.cs) ·
[WorkerClient](../../src/WolvenKit.Application/WorkerClient.cs) ·
[GUI callback](../../src/WolvenKit.Desktop/MainWindow.AssetBrowserProfile.cs) ·
[ADR 0005](adr/0005-separate-catalogue-and-payload-operations.md)

## Stage 3 validation record

Physical Apple Silicon Mac, macOS native Steam installation with 69 sources.
The baseline is the accepted Stage 2 bundle and the same installation. Candidate
runs use isolated settings and the ordinary packaged ARM64 Desktop. A temporary
managed startup hook supplies commands on Avalonia's dispatcher. No timing below
represents physical mouse input or compositor presentation.

| Scenario | Stage 2 baseline | Stage 3 candidate |
| --- | ---: | ---: |
| Ready folder command during active scan | 5.64 ms | 9.33 ms, no Worker switch |
| Metadata search during active scan with partial coverage | 4,234 ms, interrupted background and opened cold archives | 23.46 ms, explicit 1/59 Partial, no new Worker starts during the action |
| Cold Inspector open during scan | ~3,004 ms to model | 4,245 ms to model, one interactive Worker, existing archive scan resumed after the last close |
| Background resumes after last close | ~305 ms | 329 ms |
| Cold .mesh from queued GUI command to model / frame | 3,229 / 3,270 ms | 4,197 / 4,262 ms in the final profiled run |
| Local tab switch to frame | 41.80 ms, one observation | 33.24 ms p50, 53.53 ms p95, 20 observations |
| Repeat open of retained .mesh to frame | 14.74 ms | 13.59 ms, no new Worker |
| Unchanged Rescan to frame, two tabs open | — | 15.77 ms, both documents kept |
| Warm exact-hash search to frame | — | 108.25 ms p50, 142.54 ms p95, 20 samples |
| Same-archive .mesh reopen after close to frame | 41.71 ms | 16.70 ms, existing session |
| Explicit Find Uses to frame | 99.84 ms, no launch | 124.47 ms, no launch |
| Explicit Find Using to frame | 18.24 s, 7 launches | 18.09 s, 5 launches in the observed run. Still Partial and still a separate A05 bottleneck. |

The profiled cold .mesh spent 67 ms opening the archive, 2,915 ms in dictionaries,
2.5 ms extracting, 978 ms decoding and 24 ms preparing the root page. The
Worker reported 4,003 ms in total. Launch took 30 ms, Workspace reservation
took 1.30 ms, and the request and response were 237 and 12,628 bytes.
The earlier candidate cold trace took 4.19 s to the frame. These samples
show a slower cold open than the accepted Stage 2 baseline. The Reader
and dictionary times dominate. The samples do not establish the cause of the
difference or a cold improvement. The user-facing cold delay remains open. Repeated warm samples use nearest-rank
p95. There is no comparable WPF benchmark.

| Packaged startup | Cold cache | Authenticated warm cache |
| --- | ---: | ---: |
| Source coverage | 69/69 | 69/69, all restored |
| Startup to realized first-row frame callback | 2.72 s | 1.24 s |
| Full catalogue completion | 56.87 s | 3.55 s |
| Worker launches and catalog exchanges | 69 / 740 | 0 / 0 |
| Request / response bytes including headers | 154,203 / 127,819,395 | 0 / 0 |
| Sampled Desktop / Worker-tree peak RSS | 519.6 / 340.4 MiB | 446.2 / 0 MiB |
| Projection files / total bytes | 69 / 78,316,946 | 69 / 78,316,946 |

The final interactive trace, after restoring the catalogue, sampled 464 MiB
Desktop RSS and 1,246 MiB Worker-tree RSS. Peak sampled `ps %CPU` reached
184% and 418% respectively, with 100% representing one core. The full trace
used one launch and four exchanges totalling 915 request and 29,555 response
bytes. The exact-hash and tab samples launched no Worker. These are sampled
process metrics. They provide neither private footprint nor a comparable
baseline CPU sample. The first candidate's full scan took 59.81 s cold and
4.40 s warm.

RSS was sampled at roughly 100 ms intervals. The frame timing includes app
startup and ends with a realized row observed in a frame callback. Warm full
restore and warm first page are separate milestones. Re-run with the same
installation, an empty profiling settings directory for cold, then the same
directory for warm. Save the trace and count `start generation=` separately
from `ipc-written`, and use `ipc-read` lengths for response bytes. For an
Inspector breakdown, select the Herrera Outlaw `fx_cutout.mesh` after catalogue
completion, then alternate its tab with a second document.

### Checkpoint 4 decision and open items

**NO-GO for automatic indexing with open documents.** The linked macOS
sandbox test opens documents from two archives and switches local snapshots.
The standard pause preserves the live remote document. A deliberate
three-archive experiment preserved both snapshots and recovered the property
at `cookedData[120]`, but it incurred two additional Worker launches.
The same property search increased from 11.8 ms to 4,153.5 ms after the forced
session switch in the final run. A first run measured 8.6 ms and 4,229.4 ms. Desktop retains the standard pause. [Experiment implementation](../../tests/WolvenKit.Tests/WorkerIntegrationTests.cs)

A05 follow-up retains four items. Verify the single-archive textual `used_by:`
scope passed into `ResolveCoreAsync`, investigate exact-hash lookup before
projecting a whole archive, investigate versioned reuse of validated index
data, and separately review pinned WolvenKit Resources SQLite provenance,
coverage and update policy. [A05 audit and open decisions](a05-sqlite-upstream-audit.md).
The metadata catalogue has no full dependency graph.
Inspector HashService, Reader and cold rehydration costs remain open.

The targeted macOS managed and sandbox integration group passed 47/47,
including real change/rescan fixtures, rejection of a forged depot name, A03
generation, deep A04 pages, cancellation and both A05 directions. The initial
integration attempt exposed two fixture issues. Trace counting now selects logical
requests, and the temporary installation lives under a genuine directory. The
scope tests also verify concurrent filters, unchanged Rescan during a blocked
read, and the same-archive page boundary without cancelling its request.
The separate Worker lifecycle/macOS launcher group passed 15/15, including
timeout, simulated grant denial, cleanup failure, and malformed or interrupted
IPC. Native build passed for Desktop and Worker Release. The owner confirmed
the five agreed physical GUI scenarios. Checkpoint 4 remains NO-GO. A reproducible
paired Stage 2/3 cold Inspector comparison and the A05 Find Using delay remain
open. The instrumented runs
did not observe physical compositor presentation.

Windows/Linux Stage 3 runtime is **NOT TESTED**, their disk cache remains
disabled, and Windows production Worker remains **BLOCKED**.
A07/A08 remain **OPEN** in the uncovered scope.

The local ARM64 bundle and raw traces live under
`artifacts/phase3a/asset-browser-worker-stage3-macos-arm64/`. This bundle is
for local acceptance. The deployment fingerprint can invalidate Stage 2 cache
files on first use. Use the second launch of this build to verify warm restore.

### Owner GUI checklist

1. Launch the ARM64 bundle with the Steam installation configured. Confirm
   69/69 restored, then browse Game, Mods and All Sources.
2. During a scan with missing projections, browse and search an already ready
   folder. Confirm the tree, selected item and scroll anchor stay usable.
   For Partial search, select Continue and verify the result grows.
3. Open the Herrera Outlaw .mesh and a .rig from another archive. Switch
   between tabs, expand a later property page and run a property search.
   Reopen a retained resource and rescan the unchanged installation with
   both tabs open.
4. Close the last tab. Verify any pending catalogue scan resumes. Try Cancel
   and Retry or Rescan, and confirm the active installation, selected scope
   and open documents are preserved as applicable.
5. Run Find Uses and Find Using. Verify archive identities and honest Partial
   coverage on the reverse query. Note any loss of selection or tree jump.
