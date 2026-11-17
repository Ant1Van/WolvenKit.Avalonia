# Worker Performance Stage 2 · HashService

**Status — ACCEPTED on macOS ARM64/APFS in the verified implementation scope.**
The dictionary split and A05 boundary are implemented. Inspector retains full
preparation. Stage 1 remains accepted in its verified scope. The read-only image
remains an experiment. [Stage 3 scheduling](worker-scheduling.md#stage-3-scheduling-contract) is accepted for Checkpoints 1–3 on macOS ARM64/APFS.
[Stage 1 acceptance](archive-projections.md#stage-1-acceptance-history) ·
[Previous Worker investigation](../../../agent-workspace/reports/ASSET_BROWSER_WORKER_PERFORMANCE_UPSTREAM_ANALYSIS.md)

## Upstream and Stage 1 call chains

Pinned upstream is c6065b22f70cb0a53913f5440d112ab1b7dd00a4. WPF registers one
HashServiceExt for the application and calls the inherited Load on a deferred startup
thread. The load initializes the native ResourcePath, NodeRef and TweakDBID pools
and the missing-extension map. A separate custom-cache loader populates runtime pools.
Native names take precedence over runtime entries. A missing hash remains unresolved.
A guessed extension does not make the depot path known. Preserve existing native,
runtime/LXRS and missing-extension behavior. Importing WPF's mutable custom project
caches is outside Stage 2.
[Singleton](../../../upstream/WolvenKit/GenericHost.cs#L67) ·
[Deferred startup](../../../upstream/WolvenKit/App.xaml.cs#L122) ·
[Upstream HashService](../../../upstream/WolvenKit.Common/Services/HashService.cs#L61) ·
[Custom cache](../../../upstream/WolvenKit.App/Services/HashServiceExt.cs#L114) ·
[Pool precedence](../../../upstream/WolvenKit.RED4/Types/Pools/BasePool.cs#L22)

| Avalonia operation | Stage 1 dictionary behavior |
| --- | --- |
| First catalogue page on a miss | LoadArchiveNames initializes embedded usedhashes.kark and missinghashes.json. The Worker uses ResourcePathPool for names. Missing extension rules and the bounded payload signature probe retain GuessFileType and TypeUnresolved. |
| Stage 1 restore and ready navigation | Host-side CatalogIndex. No Worker or dictionary load on these paths. |
| Inspector or snapshot read | OpenForDocument runs EnsureOpen then full HashService.Load before parsing. Inspector property formatting can reach supplemental pools through RED value methods. |
| A05 reverse index and imports | Both call OpenForDocument. The reverse index starts its existing four-second scan budget after preparation. The emitted data contains ResourcePath hashes and import labels. Operand hashing uses the existing path sanitizer and does not load the full dictionary. Reader and recovery paths still need a dependency check before changing this boundary. |
| Worker lifetime | A live Worker reuses dictionaries for its archive. Switching the archive starts a fresh Worker with the existing one-file grant. |

[IPC dispatch](../../src/WolvenKit.Worker/Program.cs#L25) ·
[Catalogue and type probe](../../src/WolvenKit.Adapters/ArchiveSession.cs#L76) ·
[Inspector preparation](../../src/WolvenKit.Adapters/ArchiveSession.cs#L163) ·
[Dependency imports](../../src/WolvenKit.Adapters/ArchiveSession.cs#L219) ·
[Reverse index](../../src/WolvenKit.Adapters/ArchiveSession.cs#L286) ·
[Property formatting](../../src/WolvenKit.Adapters/PropertyProjection.cs#L70) ·
[Avalonia HashService](../../src/WolvenKit.Adapters/Upstream/HashService.cs#L64)

The pinned LookupTable already uses one UTF-8 blob and sorted key/reference arrays.
Those arrays are rebuilt for each Worker. NodeRef also walks the native table and
decodes entries containing aliases, whose insertion order affects collisions.
TweakDB transcodes its length-prefixed UTF-8/UTF-16 source before freeing the original
buffer. Stage 2 must preserve native/runtime priority and alias insertion behavior.
[LookupTable](../../../upstream/WolvenKit.Core/Helpers/LookupTable.cs#L80) ·
[NodeRef aliases](../../../upstream/WolvenKit.RED4/Types/Pools/NodeRefPool.cs#L42) ·
[TweakDB compaction](../../src/WolvenKit.Adapters/Upstream/HashService.cs#L338)

## Accepted Stage 1 baseline, fresh measurements

macOS 27.0 (26A428), ARM64, native Steam. Fresh process samples use the accepted
Stage 1 packaged assemblies and codec. The OS file cache was left in its ordinary
state. Isolated dictionary samples were taken in a temporary headless process.
macOS physical footprint from vmmap -summary is the proxy for private memory here.
RSS, footprint, cumulative managed allocations and CPU time are separate metrics.
These are diagnostic samples with limited repetitions.

| Phase | Wall | CPU | Memory |
| --- | ---: | ---: | --- |
| LoadArchiveNames | 367.63–450.60 ms | 945–1,032 ms | +176–178 MiB RSS, 26.6 MiB allocated |
| Full Load after archive names | 1.76–1.80 s | 5.11–5.89 s | +996–998 MiB RSS, 411–412 MiB allocated |
| Full dictionaries in process | — | — | 1,216–1,228 MiB RSS, about 1.2 GiB physical footprint in the sampled run |
| Split usedhashes probe | 51 ms decompress, 305 ms index | 51 + 867 ms | 26.5 MiB allocated during indexing |
| Split NodeRef probe | 62 ms decompress, 873 ms index and alias setup | 62 + 1,891 ms | 356.6 MiB allocated during indexing and alias setup |
| Split TweakDB probe | 90 ms decompress, 461 ms compact and index | 90 + 1,666 ms | 56.2 MiB allocated during compact/index |

The split probe directly invokes the same library methods. It does not separately
attribute NodeRef indexing allocations to aliases. The earlier 521 ms and 2.79 s
were historical samples. Current elapsed time is lower and memory cost comparable.

| Real sandbox Worker request | Cold, one new Worker | Warm, same Worker | Response frame |
| --- | ---: | ---: | ---: |
| Herrera mesh, CMesh | 3.03–3.09 s | — | 12,489 B |
| Herrera entity, entEntityTemplate | 3.09 s | 34.58 ms | 8,219 B |
| Herrera texture, CBitmapTexture | 2.91 s | 5.70 ms | 3,934 B |
| Herrera rig, animRig | 2.73–2.75 s | — | 7,392 B |
| Mainmenu A05 reverse index, six nonempty rows | 2.98–3.17 s | — | 1,885 B |
| Mainmenu A05 import read after reverse index | — | 195.63–196.01 ms | 390 B |

Warm requests started zero Workers. Cold document Worker RSS snapshots were
1,258–1,273 MiB with about 1.2 GiB physical footprint. The Worker+supervisor tree
peaked at 1,292 MiB. These measurements stop at Worker response. The existing real
A05 integration for using:, used_by:, cancellation and source identity passed 1/1.
Known lookup resolved Herrera's mesh. Test hash 18446744073709551614 returned null.
Missing-map hash 2695196000053194175 returned null, Contains=false and extension .mesh.

A separate comparison used the packaged ArchiveSession parser in a temporary
headless process. The comparison shim bypassed supplemental warm-up in one arm.
CR2W summaries and first pages for the four resources, reverse index and imports
matched exactly across the six compared records. Full dictionary preload was
2,176 ms and 1,214 MiB RSS. Archive names only took 370 ms and 220 MiB RSS.
First mesh parse/project still took 636–736 ms after preload and preflight,
including first reader initialization. This result is limited to those fixtures
and first property pages. Named NodeRef/TweakDB values, aliases, embedded buffers
and later pages still require dedicated parity evidence.

## Read-only ResourcePath image experiment

A temporary export of the existing sorted table stored hash, offset, length and
UTF-8 bytes. It contained 1,735,646 rows, zero duplicate hashes and 160,946,135 bytes
(153.49 MiB). The embedded usedhashes.kark is about 2.6 MiB. Fresh processes verified
full SHA-256 and mapped the opened file read-only. No production code, deployment
or trusted file format was added.

| Metric | Existing table | Mapped prototype |
| --- | ---: | ---: |
| Preparation | 365–370 ms | 87–94 ms digest plus about 0.22 ms map |
| 100,000 deterministic known-hash lookups | 60–62 ms | 46–48 ms |
| Query loop results | Same rolling checksum | Same rolling checksum |
| Managed query allocations | 17.0 MiB | 17.0 MiB |
| RSS growth after queries | about 188 MiB | about 166 MiB |
| Physical footprint after queries, one paired sample | 205.5 MiB | 34.6 MiB |

Full structural validation and use inside the actual Worker were outside the
prototype. Touched file-backed pages contribute to RSS. The deployment would
grow by about 151 MiB uncompressed. A read-only view needs independent integrity
and deployment immutability checks. The measured result justifies further
evaluation after the load-boundary work, with a separate adoption decision.
[.NET read-only file mapping](https://learn.microsoft.com/dotnet/api/system.io.memorymappedfiles.memorymappedfile.createfromfile)

## Approved architecture and verification order

1. **Split existing load boundaries first.** Keep embedded KARK data and the
   ResourcePathPool contract. In HashService.cs, make archive-name, NodeRef and
   TweakDB initialization independently once-only, with coherent full Load/Loaded
   and deterministic failure. In ArchiveSession, separate A05 preparation from
   Inspector preparation. Use the minimum proven A05 requirement only after testing
   labels, partial reporting, cancellation and real/synthetic reader paths. Keep
   required preparation outside the existing reverse-index four-second timer.
   Unverified paths retain the established loading behavior.
2. **Gate Inspector laziness on exact behavior.** Check the pinned reader, nested
   buffers and property traversal for actual supplemental use. Initialize each
   pool before its first observable use or dependent runtime insertion, including
   queries that occur before formatting. Check NodeRef alias first-insertion order
   against native/runtime data and require known nonempty TweakDB/NodeRef results.
   If the necessary boundary cannot be made safe within the approved scope,
   keep that Inspector load eager. Do not replace known names with numeric text
   merely because the first-page sample still matches.
3. **Reassess a deployed image after steps 1 and 2.** If cold cost is still material,
   test one read-only provider through the existing neutral LookupTable/BasePool
   seam, using the repository's staged upstream build if needed. The pinned
   checkout remains read-only. Keep one native provider per pool. Pin generator
   version, schema, upstream SHA and source digests. Tie the artifact to trusted
   deployment identity. Validate the opened handle, exact byte digest, range,
   counts, ordering, collision behavior and UTF-8. Open only an immutable trusted
   deployment artifact, with bounded reads and a non-executable, non-inheritable
   view. Never accept a map from IPC, user app data, a mod, a project or projection
   cache. Optional image failure falls back to the embedded data under unchanged
   sandbox policy. Enable the image only after real Worker measurements include
   validation and page-fault costs, with package growth and warm performance
   reviewed.
4. **Protect Stage 1.** The current projection key fingerprints Worker assembly
   bytes, including embedded dictionaries and classification. If classification
   inputs move outside the assembly, bind the candidate artifact's authenticated
   identity, schema and classification version before allowing restore. A fallback
   whose classification semantics differ must invalidate the projection. Preserve
   IPC limits, one-file grants, A03 sessions and existing platform behavior.
   Stage 3 scheduling requires its own review after Stage 2 verification.

[Deployment fingerprint](../../src/WolvenKit.Desktop/MainWindow.ArchiveProjection.cs#L15) ·
[Staged build](../../scripts/build.py#L59) ·
[macOS Worker deployment permissions](../../src/WolvenKit.Sandbox/Mac/MacWorkerSandboxLauncher.cs#L94)

### Acceptance and measurement

- Compare known and unknown hashes, classifications, LXRS/runtime precedence,
  collision and fallback behavior and NodeRef/TweakDB aliases or labels. For an
  optional binary image, compare all exported rows during generation and reject
  malformed images and untrusted replacements. Verify embed fallback.
- On the real macOS sandbox Worker, verify mesh, rig, ent, xbm, using: and used_by:,
  A05 bounds and cancellation, nested buffers and property search/paging. Preserve
  Stage 1's 69/69 cold catalogue and zero-Worker warm restore, Game / Mods / All
  Sources, multiple A03 tabs and Cancel / Rescan. Produce one macOS ARM64 package
  for owner GUI acceptance.
- Compare alternating baseline/candidate runs on the same Mac and game version
  with at least five fresh-Worker measurements per scenario after stabilization.
  Report medians and maxima, and use a larger sample before claiming p95.
  Separate dictionary, reader and projection time. Record CPU, managed allocations,
  physical footprint, sampled RSS, Worker starts, IPC byte counts and image size.
  For an image, measure validation and real query paging. Require a repeatable
  end-to-end improvement in real Worker latency or private footprint with no
  material regression in warm lookup, fallback, payload identity or cancellation.
- Reproduce the A05 baseline with the Stage 1
  [environment and Worker supervisor](archive-projections.md#performance-and-diagnosis)
  and test filter A05RealDependenciesUseBothDirectionsAndKeepArchiveIdentity.
  For HashService, initialize the identical packaged codec, use a fresh process
  per run, measure LoadArchiveNames and full Load separately, and capture vmmap
  after each phase. For the isolated map comparison export the pinned table in its
  existing order, replay the same 100,000 lookups using seed 2712, and compare the
  verified full-file read and query costs. Repeat GUI measurements with the
  existing Desktop profiler. There is no comparable timed WPF run.
- Windows/Linux Stage 2 runtime is NOT TESTED. Stage 1 disk
  cache remains disabled on those platforms and Windows production Worker remains
  BLOCKED. A07 and A08 remain OPEN for uncovered scope.

Baseline package SHA-256 values were
f66ba30a533f688d87c7cf2cdd48a224f352c849dd2ae30de224d48829299022 for Worker and
61a3b6d388dba74499b0de3c224d49a5b05e4fc8e90995e4ef689764886c5a2d for Adapters.

## Approved implementation plan

**Scope.** Ship the embedded dictionary split and enable each reduced initialization
path only where the named resources, aliases and reader outputs match. Retain the
approved full preparation on an unproven Inspector path. This plan covers no product
binary image, pool provider replacement, sandbox or launcher changes, IPC changes,
Stage 3 scheduling, or changes to A06/A07/A08.

### 1. Pin the baseline and test independent initialization

- [ ] Preserve the accepted Stage 1 bundle as the comparator. Record build digest,
  game-source stamps, fixture depot names and hashes from the baseline above.
  Add a targeted test file in `tests/WolvenKit.Tests` for parallel callers, full
  Load after a partial load, the Loaded completion contract and an initializer
  that fails. Use a counting initializer seam in tests instead of repeating
  multi-gigabyte data loads. Run these tests before the implementation.
- [ ] In [HashService.cs](../../src/WolvenKit.Adapters/Upstream/HashService.cs#L38),
  give archive names, missing extensions, NodeRef including alias publication,
  and TweakDB their own once-only initialization and retain one HashService per
  Worker. Keep ResourcePath, NodeRef and TweakDB ownership in the existing pools.
  Make concurrent callers wait for a group's outcome. Cache a failed initialization
  and expose the original error for operations that need that group. A partial
  success does not complete Loaded. Repeated full Load calls share one terminal
  result and preserve the original exception. Do not retry inside the same Worker
  when a failed initializer may already have modified a pool.
- [ ] Keep missing-extension preparation explicit on the catalogue and formatting
  paths that need it. Test unknown hashes, known names without extension guesses
  and unknown paths with a guessed extension. Keep GuessFileType and TypeUnresolved
  independent of loading the supplemental pools. Verify both native-before-runtime
  and LXRS-before-native order with a disposable LXRS archive and a native match.
  No test should infer that an extension turns a hash into a resolved path.

### 2. Prove the A05 preparation boundary

- [ ] In [ArchiveSession.cs](../../src/WolvenKit.Adapters/ArchiveSession.cs#L231),
  keep archive preflight, the existing CR2W import parser, embedded buffer and
  recovery traversal. Exercise that parser with archive names loaded and supplemental
  groups withheld. Compare labelled imports, nonzero edges and scan coverage to the
  full baseline. Include native, LXRS/runtime and genuinely unknown hashes.
- [ ] Use the least preparation that passes parity for imports and reverse indexing.
  Imports need depot labels. Reverse rows emit hashes, but the current implementation
  reuses the import reader. Start with the shared archive-name path if proven.
  Require evidence before skipping depot preparation for reverse indexing separately.
  Move preparation before the existing four-second timer and preserve the byte and
  edge budgets. Assert zero NodeRef/TweakDB initializations only on the paths shown
  independent of them. Keep the production fallback for unverified parser paths.
- [ ] In [WorkerIntegrationTests.cs](../../tests/WolvenKit.Tests/WorkerIntegrationTests.cs#L129),
  extend the focused real fixture or add one companion check for both query directions,
  labels, partial outcomes and cancellation followed by a successful query. Measure
  cold and warm user-request latency independently of the internal scan timer.

### 3. Qualify Inspector laziness

- [ ] Keep [the existing Inspector preparation](../../src/WolvenKit.Worker/Program.cs#L49)
  while locating the first use of supplemental pools in parsing, conversion, nested
  buffers and property projection. Start with mesh, rig, ent and xbm. Add positive
  fixtures or real values with nonempty resolved NodeRef, alias and TweakDB labels.
  Compare first and subsequent pages, search, unknown values and fallback after
  cancellation. Exercise multiple A03 tabs across archive changes.
- [ ] Defer a group only if the first observable lookup or dependent runtime/alias
  insertion reliably initializes it before reading a value. Compare display strings,
  aliases, hash identity, and results of later pages with the full preload. If the
  required hook lies outside the approved seam or the corpus lacks positive evidence,
  retain full preparation for that Inspector path. Record which case prevented a cut.
  Track reader/parse, projection and supplemental load durations separately.

### 4. Verify integration and deliver the candidate

- [ ] Run only the changed managed tests and relevant native integration cases using
  the Stage 1 supervisor setup and the test filters for A03 document IDs, A04 search,
  A05 dependencies, archive projection restore and Asset Browser integration.
  Keep tests/cache profiles isolated from the owner's settings. Prove 69/69 cold
  catalogue coverage and that a second launch of the same candidate restores 69/69
  with zero catalogue Worker starts. Keep the current deployment fingerprint.
  Changed assembly bytes can cause one miss on upgrade, followed by warm restores
  under the new build. Check Rescan, Cancel, stale/cache rejection and reader recovery.
- [ ] Once stable, alternate the baseline and candidate on the same Mac and Steam
  corpus. Record initialization counts and per-group timings, CPU/allocations,
  footprint and RSS, IPC bytes and Worker starts for cold/warm Inspector and A05.
  Use the existing real Startup/Render profiler with one macOS ARM64 candidate
  package. Include a short manual checklist for Game / Mods / All Sources,
  multiple CR2W tabs, named values and A05.
- [ ] Update this document with actual results, the projection/Worker documentation,
  the platform matrix and roadmap. Update ADRs only for contracts changed by the
  implementation. Record whether the existing read-only image result merits a
  separate production proposal, with package/verification costs and Windows/Linux
  runtime evidence still pending. Deliver the candidate for owner acceptance.

## Stage 2 implementation and validation

**ACCEPTED on macOS ARM64/APFS.** The owner passed all five agreed physical GUI scenarios.
Release Worker and Desktop builds passed with zero warnings and errors.
The packaged Worker and Adapters SHA-256 values are
72d57e80013654ea649851e9fc0cdd684233c1ce8472c2b57a6f098d1b6f4444 and
6b3e508bb912b81f057010b239098e7c9249fbbbecef916976b4999fc8a35abb.

### Worker contract

- The Worker owns one HashService. Archive names, missing extensions, NodeRef with
  aliases and TweakDB each initialize once. Callers of the same group wait for
  publication. A group's error is terminal for that group during the Worker lifetime.
  An independent group is still usable. Full Load requires all four and Loaded
  completes only when full Load succeeds or faults. Repeated full loads give the
  same outcome. NodeRef uses the existing pool publisher. Worker operations that
  may use aliases enter the NodeRef initialization gate before parsing.
- Cataloguing activates ResourcePath and missing extensions. IPC, GuessFileType
  and fallback ordering remain unchanged. A05 imports and reverse index prepare
  ResourcePath and NodeRef on entry. They no longer load TweakDB or the
  missing-extension table. The reverse index uses the same import reader,
  and the existing four-second scan timer starts after required preparation.
- Inspector still initializes all four groups before parsing. The pinned RED
  reader converts strings to NodeRef before formatting, including through nested
  package readers. This can register runtime names and aliases. Preserving the
  existing native-first alias setup is within the verified scope. A formatter-only
  lazy loader would miss this boundary. TweakDB remains eager in Inspector, where
  named later-page and embedded-buffer behavior must be preserved. The
  implementation makes no Inspector cold-speed improvement claim.
- The artifact format remains embedded KARK and JSON. Deployment fingerprinting
  already binds the changed assembly bytes, so an upgrade can rebuild the old
  cache once. Restart on the same new bundle uses the existing authenticated
  restore. Sandbox, launcher policy, IPC limits, and the A03 document lifecycle
  are unchanged.

[HashService initialization](../../src/WolvenKit.Adapters/Upstream/HashService.cs#L37) ·
[A05 preparation](../../src/WolvenKit.Adapters/ArchiveSession.cs#L238) ·
[Pinned RED NodeRef parsing](../../../upstream/WolvenKit.RED4/Types/IO/Red4Reader.cs#L298) ·
[Pinned package NodeRef parsing](../../../upstream/WolvenKit.RED4/Archive/IO/RedPackageReader.cs#L422)

### Evidence

The focused managed and real Worker suite passed **25/25**, with zero skips. It
covered concurrent group/full calls, prior partial initialization, original errors,
no early extension publication, synthetic CR2W/LXRS imports with injected failing
TweakDB and extension loaders, both real A05 query directions with nonzero edges
and cancellation, Stage 1 cache validation, Reader failure handling, A03 Worker
switches and A04 search beyond the first property page. A real Worker opened the
synthetic named Inspector fixture after A05 on the same archive. The test retained a
packaged NodeRef path and the real TweakDB label Items.Preset_Unity_Default in
later-page queries and property search. A separate real archive test exercised
resolved inline buffers.

In an isolated process with the actual packaged data, both builds matched the
known Herrera native path and the runtime-only path with either insertion order,
unknown hash fallback, the .mesh extension guess, 766,095 native alias entries
and positive alias resolution. The sampled c_santo_domingo alias resolved using
the stored key. A fresh memory slice with identical text returned empty on both
builds. This also matches the pinned comparer, whose hash comes from the memory
object. Stage 2 retains that upstream behavior.
[Focused tests](../../tests/WolvenKit.Tests/HashServiceInitializationTests.cs) ·
[CR2W and LXRS tests](../../tests/WolvenKit.Tests/DependencyPreparationTests.cs) ·
[Pinned alias comparer](../../../upstream/WolvenKit.RED4/Types/Helper/MemorySequenceEqualComparator.cs#L9)

### Performance, same Steam installation and fixtures

Five alternating baseline/candidate sandbox Worker runs. Cold opens start a fresh
Worker per fixture. Warm reopens reuse the same Worker. All paired request
scenarios retained the same Worker-start count and response-frame size. The values
below are medians. Raw per-run logs are next to the acceptance app.

| Metric | Stage 1 | Stage 2 |
| --- | ---: | ---: |
| A05 cold reverse index | 3.251 s | 2.749 s |
| A05 cold import read | 3.083 s | 2.600 s |
| A05 warm import read | 205 ms | 214 ms |
| A05 reverse-index CPU | 7.60 s | 5.71 s |
| A05 Worker RSS after reverse index | 1,273 MiB | 835 MiB |
| A05 physical footprint, one paired sample | ~1.2 GiB | 795.6 MiB |
| Mesh Inspector, cold / warm | 3.082 s / 4.24 ms | 3.074 s / 3.61 ms |
| Rig Inspector, cold / warm | 2.907 s / 2.37 ms | 2.842 s / 2.57 ms |
| Entity Inspector, cold / warm | 2.991 s / 12.21 ms | 3.051 s / 12.48 ms |
| Texture Inspector, cold / warm | 3.045 s / 1.79 ms | 3.021 s / 1.92 ms |

The candidate cuts cold A05 time by about 15–16%, CPU time by about 25% and
retained Worker RSS by about 438 MiB. Inspector times remained in the baseline
range. In the isolated group probe, ResourcePath took 442 ms and allocated 26.54 MiB.
Missing extensions took 11 ms and allocated 0.09 MiB. NodeRef with aliases took
1,165 ms and allocated 355.69 MiB. TweakDB took 553 ms and allocated 56.23 MiB.
CPU times were 1,022, 12, 2,621 and
1,550 ms respectively. Isolated allocations describe managed bytes, while the
A05 RSS change includes native string buffers.

One additional paired measurement used the full ArchiveWorkspace query path
on the same installation with empty in-memory projections. The Mainmenu using:
query went from 2.967 to 2.625 s and used_by: from 10.642 to 10.077 s. Each
returned the same resource hash and Partial coverage in both builds. The
used_by: case still launched 15 Workers and transferred 14,146,918 response
bytes while resolving the live source and its imports. This is one sample and
a separate cost from the dictionary initialization.

A real Avalonia launch indexed **69/69** with 69 Worker starts, 740 catalogue
requests and a first realized row at **1.89 s**. The new process restored **69/69**
in 2.09 s with **zero Worker starts and zero catalogue IPC**. First row at 0.94 s.
The on-disk snapshots totalled 74.69 MiB in both runs. The single cold Desktop
RSS sample was 540 MiB versus 424 MiB in the prior Stage 1 run. Cold cumulative
managed allocation remained approximately 634 MiB in both. The Desktop DLL is
byte-identical; the Desktop RSS variation is unresolved, and the samples do not
establish a repeatable Desktop memory improvement or regression. No equivalent
WPF benchmark was available.

The separate ResourcePath image experiment still shows an isolated benefit but
would add approximately 151 MiB uncompressed and requires runtime security and
packaging validation. This candidate uses the embedded ResourcePath table on
all platforms. Adoption of a mapped image requires a new decision. Windows/Linux
Stage 2 runtime remains **NOT TESTED**, and Windows production Worker remains
**BLOCKED**.

### Owner acceptance checklist

1. Launch the Stage 2 macOS ARM64 bundle on the native Steam installation.
   Wait for 69/69, restart, and check that all 69 restore. Switch Game, Mods and
   All Sources and open a known Herrera folder.
2. Open mesh, rig, ent and xbm resources across archives. Check two tabs, a later
   Inspector page and property search, including any resolved NodeRef/TweakDB values
   on the selected resources.
3. Run using: and used_by: on a known dependency pair and verify resource labels.
   Cancel a running request, retry, then Rescan unchanged input. Check that the
   open document and tree selection remain available.

The owner confirmed 69/69 cache restore, Game / Mods / All Sources, opening mesh,
rig, ent and xbm, multiple documents with properties/search/dependencies, and
Cancel / Retry / Rescan. The owner observed no functional regression in this scope.

Cold mesh opening felt like approximately five seconds in the GUI. This was an
owner observation without instrumented timing. Find Uses and Find Using also
felt slow. The measured 15-start used_by case remains an open performance issue.
The dictionary split and A05 gain are accepted in the implemented scope. Inspector
still uses full HashService preparation and the read-only ResourcePath image
remains experimental. Stage 3 is accepted in its verified macOS ARM64/APFS scope. A07/A08 remain open in their uncovered scope.

### Reproducing the selected test run

Use the Stage 1 [environment and Worker supervisor setup](archive-projections.md#performance-and-diagnosis)
with the Stage 2 package. Set WK_TEST_A04_ARCHIVE to the approved synthetic
phase3a-large.archive containing the 121-or-more property entries used in the A04
test. Use this filter in the existing test command.

```text
FullyQualifiedName~HashServiceInitialization|FullyQualifiedName~DependencyPreparation|FullyQualifiedName~A03DocumentIds|FullyQualifiedName~A04SearchReveals|FullyQualifiedName~A05RealDependencies|FullyQualifiedName~ResolvedInlineBuffers|FullyQualifiedName~WorkerRejectsBadArchive|FullyQualifiedName~ArchiveProjectionStore|FullyQualifiedName~AssetBrowserScope|FullyQualifiedName~AssetBrowserIntegration
```
