# A05 relationship snapshots

The [upstream audit](a05-sqlite-upstream-audit.md) records provenance, source contracts and the physical schema. The [in-process Reader](reader-in-process.md) keeps the three relationship tables, product identity, HMAC, recovery and local snapshots. Published result hashes resolve through the original archive source cache. Live lookup and snapshot generation read RED4 imports in the Desktop process. The descriptions of Worker fallback below record the earlier accepted A05 implementation and its regression fixtures.

```mermaid
flowchart LR
  UI["Asset Browser / CR2W document"] --> A["A05 relationship commands"]
  A --> S["Authenticated SQLite snapshot"]
  A --> R["In-process RED4 imports"]
  S --> M["Original archive source cache"]
  R --> M
  M --> UI
```

## Query and trust contract

- The Asset Browser context commands **Find used files** and **Find files
  using this** take the selected catalogue row. The existing Inspector
  commands take its open document. Both use the authenticated official
  Resources database when available. Find Uses reads outgoing edges by
  selected archive basename, source kind and hash. Find Using reads distinct
  incoming owner hashes from the reverse index. A successful query with no
  matches ends the lookup, including for a mod with no outgoing Resources row.
- Published hits go to the main list. Both directions map hashes against the
  entire connected catalogue, following the pinned upstream Asset Browser.
  The result keeps the winning catalogue row and its archive identity. A
  ready catalogue needs no Worker. A cold catalogue can use exact-hash
  metadata queries or bounded hash batches. The Resources route does not run
  the Worker's relationship commands or build a local snapshot.
- [Pinned ArchiveManager](https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Modkit/Managers/ArchiveManager.cs)
  adds EP1, Base, REDmods, then legacy mods. Game groups use prefix rank and
  ordinal path. REDmod folders retain directory enumeration order and their
  archives are descending ordinal. Legacy archives are ascending ordinal.
  Pinned DynamicData 9.1.1 replaces a row with the next occurrence of its
  hash in that load sequence. Avalonia applies the same selection to a
  freshly scanned inventory, with manually connected archives in connection
  order afterwards. The regular catalogue keeps its own precedence.
- A Resources query failure and an absent Resources product have separate
  diagnostics. Both allow the existing bounded lookup with the local
  snapshot or Worker. **Retry live** explicitly bypasses both SQLite products.
  The text operators using: and used_by: retain their existing scope and
  composition rules, including the single-archive used_by: operand.
- Locally generated coverage binds the game archive basename (or the absolute
  path for mods/manual origins), source kind, native
  version, absolute path and Reader semantics version. This is exact local
  identity on macOS ARM64/APFS. The Workspace rechecks archive version and
  installation generation before returning confirmed results. File-level
  completeness can support an outgoing query even when other archive files
  remain incomplete. Incoming queries reuse the confirmed edges for an exact
  enumerated snapshot and report Partial where readers omitted data. Retry
  live explicitly invalidates the relevant in-memory dependency results and
  invokes the current bounded Worker scan. In the local/textual path, changed
  or uncovered sources invoke it automatically. Failed resources are not
  reparsed on every ordinary reverse request. Repeated requests retain
  bounded stamp-keyed outgoing and reverse results.
- Resources answers describe the released database. Exact evidence of the
  current installation remains tied to local coverage. The textual route
  can show historical suggestions separately. Opening a Resources hit uses
  the current catalogue and the normal document grant. Database rows supply
  no filesystem path or access authority.
- Text origin resolution uses ready projections in precedence order. For an
  uncatalogued archive, a Worker exact-hash query reads the archive index and
  resolves at most one entry. Full archive projection, normal resource naming,
  GuessFileType and LXRS handling remain available. Payload operations always
  enforce the existing Worker rules.
- A signed SQLite INTEGER preserves all 64 hash bits. The local and textual
  route retains owner identity and its 32,000-owner limit. Published reverse
  lookup applies its 32,000-hash limit after SQL deduplication. The host
  reports a reached SQL limit as Partial. Existing IPC filter and frame
  limits remain in place.
  SQLite work runs off Avalonia's dispatcher. Its native progress handler
  observes cancellation.

## Schema and lifecycle

| Table | Columns | Constraints |
| --- | --- | --- |
| Archives | Id, Name, Source | Integer primary key and unique Name/Source |
| Files | Id, ArchiveId, Hash | Cascading FK to Archives and unique ArchiveId/Hash |
| RedFileUse | RedFileId, Hash | Cascading owner FK, composite primary key and reverse index Hash/RedFileId |
| RelationshipCoverage | ArchiveId, Version, Complete | Archive FK and PK, opaque exact version and boolean coverage |
| RelationshipIncomplete | RedFileId | File FK and PK, records partial or unreadable owners |

The published IDs and relationships survive preparation. Upstream DDL allows
NULL source. The verified 2.3.0 artifact has only Base and EP1 sources.
Generated databases require a source kind. The application ID is 0x574B4135
and user_version is 1. A preparation validates foreign keys and SQLite quick
check. SHA-256 pins are in [RelationshipSnapshotStore](../../src/WolvenKit.Relationships/RelationshipSnapshotStore.cs).

1. **Download and install WolvenKit Resources** acquires the pinned official
   ZIP and streams it to private staging. It verifies size/SHA-256, requires
   exactly one red.kark entry, verifies its checksum and header, decodes to a
   file mapping, verifies the raw DB digest, creates the reverse index and
   publishes the SQLite product. Normal startup is offline. A corrupt
   cached download is quarantined under a unique rejected name before retry.
2. **Import Resources ZIP, KARK or database** supports the same end-to-end
   preparation for a local file without requiring an external utility.
   Foreign KARK data is copied into private verified staging before decoding.
   The pinned upstream envelope is KARK plus a little-endian uint32 raw
   length. A separate entry in the existing guarded native decoder admits
   the exact released compressed/raw sizes, serializes admission and retains
   guard pages. It uses file mappings and bounded native staging, not
   hundreds of MB of managed arrays. Ordinary resource decoder bounds remain
   unchanged. Native decode is a single non-interruptible call. Cancellation
   is checked before and immediately after it, and before publication.
3. **Build / update installation relationships** snapshots the current source
   list and visits each source with a proven native identity. An unchanged
   exact version is reused across restarts. A changed source is rebuilt
   through the existing single-archive Worker. Each completed source is
   published independently, so cancelling a later source preserves earlier
   work. Build snapshot for selected archive forces a source rebuild.
4. The additive ReadRelationshipBatch IPC operation returns at most 256 rows
   and 16,384 edges with a four-second cooperative batch budget. It uses
   existing framing, request deadlines and Worker memory accounting.
   Catalogue hashes, offsets, total counts, target counts and duplicate hashes
   are verified in Desktop. The response stays within the existing frame cap.
   Stored non-CR2W resources can be classified from four signature bytes.
   CR2W files without buffers use their upstream import table without
   constructing an unrelated RED object graph. Buffer-bearing files retain
   the complete collector and hash-only imports. The relationship semantics
   key is wk-a05-live-imports-v3.
5. OutOfMemory from an individual parse produces an incomplete owner and a
   request to retire that Worker session after the response. Cleanup precedes
   the next grant. If a batch fails before replying, the same offset is
   retried for one owner. A second failure is recorded only after its
   owner hash is confirmed through the Worker catalogue. Such owners stay
   incomplete, including after restart. A failure to confirm identity or
   clean up aborts the operation. The 2 GiB process-tree limit is unchanged.
6. Preparation validates SQLite, closes and flushes staged bytes, seals them
   with HMAC-SHA256 and atomically replaces the small current manifest after
   publishing a unique completed DB. A previous-product manifest enables
   **Restore previous relationship data** after a bad update. Published
   products open read-only as immutable URIs, with WAL/SHM rejected.
   Authentication is memoized only with native identity. A failure in one
   product leaves the other product and live path available with diagnostics.
   Both SQLite products and source versions are independent of cached
   catalogue authority.
7. The store normally retains two healthy publications it created in its
   current process. Cleanup confirms the recorded native file version and
   protects the previous recovery product. Additional damaged, altered or
   pre-existing snapshots remain preserved. A malformed manifest is moved
   to a unique rejected name during explicit repair. Recovery locations are
   reported to the user. Previous-product restoration verifies HMAC and schema
   before switching the manifest. Orphan cleanup remains a maintenance task.
   Restoration is per product. Failure or cancellation after a completed restore
   reports the completed count, failing product and recovery-manifest path.
   Completed restorations remain active. Rename publication is not a power-loss
   durability claim.

macOS derives a separate relationship key from the existing Keychain secret.
The portable provider code can build on Windows and Linux. Their authenticated
storage adapters are open and runtime is NOT TESTED. Windows production
Worker remains BLOCKED. The single-file grant, 2 GiB process-tree cap,
16 MiB IPC limit and ArchiveProjectionStore authentication policy stand.

## Maintaining and testing

Verify the official ZIP, KARK and expected raw data using the audit before
changing the release pin. Review DDL and source policy. Bump the schema version
when format or trust semantics change. Bump RelationshipReaderVersion in
[ArchiveWorkspace](../../src/WolvenKit.Application/ArchiveWorkspace.Relationships.cs)
when imports, hash or coverage semantics change. Keep the relationship data
key separate from ArchiveProjectionStore. Continue offering the original live
path for unverified or changed resources.

Filter the managed test runner to RelationshipDatabaseTests. Set
WK_TEST_RESOURCES_DB to an audit-verified decoded Resources 2.3.0 copy for the
real product test. Set WK_TEST_RESOURCES_ZIP to the original ZIP and
WK_TEST_RESOURCES_CODEC to the built native library to exercise the full builtin
path. The physical Worker subset uses the packaged macOS
supervisor, WK_TEST_WORKER, WK_GAME_ROOT and the A04 fixture. See [validation](#validation).

## Validation

This section records the initial SQLite candidate on macOS ARM64/APFS.
The current owner result is in [Resources Parity acceptance](#physical-owner-acceptance-of-resources-parity).

| Checkpoint | Result |
| --- | --- |
| A · foundation | SQLite schema, both directions, signed hashes, origin keys, reverse index, limits and query cancellation verified. |
| B · lifecycle | Verified ZIP acquisition path, decoded release install, indexed atomic publication, repeat local build and offline reopening. Real ZIP → KARK → mapped DB → indexed SQLite preparation is built in. |
| C · A05 integration | SQLite and Worker use the existing Asset Browser and Inspector. Exact local snapshot, historical Resources suggestions and explicit Partial are separate outcomes. |
| D · parity fixes | Single-archive textual used_by scope regression, exact-hash cold lookup, bounded versioned reuse, and origin-preserving joins verified. |
| E · platform and GUI | macOS package and real-data validation below. Owner GUI acceptance was open at this checkpoint. Windows x64 and Linux ARM64 cross-builds passed. Both runtimes remain NOT TESTED. |
| F · documentation | Architecture, ADR, audit pointers, roadmap, platform matrix and existing A05 record updated. |

### Results on the physical Mac

- Desktop/Worker Release passed. The targeted final real Worker and managed
  suite passed 51/51. The subsequent presentation and host-filter check
  passed 14/14 and overlaps the earlier tests. Worker lifecycle and macOS
  sandbox tests passed 15/15. Coverage includes the real Resources 2.3.0
  install, signed hash and origin, stale identity, corrupt/forged data,
  cancellation and previous-product preservation, large result sets,
  archive changes, A03 remote generations and A04 property paging.
- The final GUI package catalogued 69/69 native Steam sources in 56.77 s.
  The authenticated warm restore took 2.91 s with **zero Worker starts**.
  First resource row callback was 2.65 s cold and 1.22 s warm. Sampled peak
  Desktop/Worker-tree RSS was 516.5/340.7 MiB cold and 451.9/0 MiB warm.
  These catalogue runs use the same input installation as Stage 3. The final
  packaged build after the pagination fix repeated the warm restore in 3.15 s
  with 69/69 hits and zero Worker starts.
- The original released database prepared successfully on disk. The
  resulting file was 623,951,872 bytes from a 437,616,640-byte input.
  A packaged import took 7.83 s, including validation and publication.
  A local snapshot of 53/53 real mainmenu resources occupied 40,960 bytes.
  Two resources were incomplete. Generation took 2.98 s in the packaged
  run and 3.97 s in a separate real Worker integration. Catalogue coverage
  and relationship coverage are independent.
- An Avalonia startup hook issued the same model commands on the
  dispatcher in the accepted Stage 3 and candidate packages. It observed
  callback timing and dependency row realization. The one-archive paired
  fixture is a byte-for-byte copy of the real Steam mainmenu archive.
  Cold commands follow explicit Worker release after opening the source;
  warm times are medians of three observations. The callback measures UI
  readiness and carries no compositor claim. Cold samples are individual.

| Same fixture and scope | Stage 3 cold / warm | Candidate cold / warm | Candidate result |
| --- | --- | --- | --- |
| Find Uses, complete file, 21 displayed matches | 3,454 ms / 24.5 ms | 71.6 ms / 33.3 ms | SQLite, zero launches or archive IPC. Stage 3 cold used one launch and 2,844 IPC bytes. |
| Find Uses, partial file, one displayed match | 3,798 ms / 299.8 ms | 3,927 ms / 299.3 ms | SQLite plus live verification. One cold launch, 612 IPC bytes. |
| Find Using, incomplete archive, two displayed matches | 3,968 ms / 16.6 ms | 4,024 ms / 16.6 ms | Rechecked 2 owners instead of scanning 53. One cold launch, 3,071 IPC bytes. Warm uses zero. |

An isolated run of the production SQLite store on the same published input
measured 8.57 s wall and 8.27 s CPU for import, with 89 MB RSS at completion.
First authenticated open was 434 ms including the full-file seal check.
Subsequent stamp-verified opens were 0.29–0.58 ms. First indexed incoming
and outgoing lookups in that process were 5.56 ms and 1.36 ms, with repeat
lookups at 0.05–0.10 ms. These timings exclude result mapping and the UI.

The same Herrera Outlaw .mesh scenario across the actual connected
installation took 19.11 s to the cold reverse callback with five Worker
starts and 35,086 IPC bytes. It gave Partial, zero confirmed matches in the
scanned subset and five historical suggestions. The previously accepted
Stage 3 observation was 18.09 s and five launches. One warm continuation
added three archives and took 11.96 s. Once the bounded in-memory reverse
indexes were ready, repeated callbacks were 50–71 ms with zero Worker IPC.
This does not demonstrate improvement of the broad cold Find Using.
Exact archive-version evidence and verified coverage for the installed game
remain the limiting inputs. Comparable WPF GUI timing is unavailable.

### Manual owner check

1. Open the candidate on macOS with the Steam installation configured.
   Restart once and confirm 69/69 warm archive restore. Check Game, Mods and
   All Sources.
2. From Relationship Data, import the exact original decoded Resources
   2.3.0 database. Verify the installed state survives offline restart.
   Search a record with Partial coverage, expand Historical Resources
   suggestions and verify that the main list counts confirmed matches only.
3. Select the real mainmenu archive and build its local snapshot. Check
   progress and cancellation. With the archive selected, try Find Uses and
   Find Using for known assets. Verify origin, the same results after restart
   and explicit Partial where there are incomplete resources.
4. Search with using: and used_by: in a single archive, then All Sources.
   Verify the origin stays in scope for single-archive used_by: and that
   different archive origins remain visible in All Sources. Try a mod
   override and confirm a historical baseline edge is not claimed for it.
5. Open two Inspector tabs and repeat a dependency lookup after an unchanged
   Rescan. Confirm both snapshots and selection remain valid. Test Retry
   after Cancel and change the installation to a disposable fixture.

The local bundle and trace records are under
`artifacts/phase3a/a05-sqlite-macos-arm64/`. The traces retain model and frame
boundaries independently of SQLite timings.

The earlier partial-candidate measurements above are retained as history.
The completion iteration below supersedes its data-preparation and repeated
reverse-fallback behavior. Windows/Linux runtime remains NOT TESTED.


## A05 completion validation

This section records the local-coverage candidate on macOS ARM64/APFS.
The earlier partial-candidate figures and the full installation coverage
build are separate validation runs.

The production download/import path was executed against the official HTTPS
release in a disposable private profile. ZIP download, SHA-256 validation,
KARK extraction, guarded mapped decode, raw SHA-256 validation, SQLite index
preparation and authenticated publication completed in 16.79 s. The process
used 7.00 s user CPU and 1.84 s system CPU. `/usr/bin/time -l` recorded
1,079,148,544 bytes peak RSS and 573,032,104 bytes peak physical footprint.
The existing large installation build was active concurrently, so wall time
is an observed loaded-machine measurement. A first authenticated open took
314.73 ms. Reusing the already verified ZIP took 65.65 ms and did not download
again. A deterministic transport test separately rejects network access on
that repeat request.

The supported release is Resources 2.3.0. A new upstream release requires
reviewing its hashes, schema, envelope and memory budget before updating the
pin. The importer does not admit arbitrary large KARK files. Downloading the
same release again is safe and leaves the prior working DB available until
publication. The local relationship build is an explicit, potentially long
operation. It is not repeated at startup or for each dependency query.

Coverage describes declared CR2W imports, including collected nested-buffer
imports, under the recorded Reader semantics. It does not infer runtime
ArchiveXL substitutions, script-generated paths or arbitrary non-CR2W links.
Non-CR2W resources have no CR2W import table. Recovered parser events, limits
and failed reads remain incomplete even when some confirmed edges were read.
A sample of eight incomplete EP1 resources was re-read through the live Worker.
Each still returned Partial with nonzero imports (5–149 edges), confirming
that incomplete does not mean an empty resource or a discarded catalogue.

An unchanged installation update counts reused origins separately. Its
incomplete-resource counter describes newly processed origins, not a claim
that reused origins are complete. Query-time Partial remains authoritative.
Current-query coverage excludes obsolete origins kept in older local data.

### Completion checks recorded so far

- Targeted managed and real sandbox Worker group passed 55/55. Coverage includes
  hash-only imports, exact origin/scope, Worker session switching, A03 snapshots,
  cancellation and dependency mapping.
- Actual ZIP/raw DB import tests passed 8/8, including the builtin decoder,
  offline reuse, invalid inputs and retention of working data.
- Recovery/origin regressions passed 3/3. They cover cumulative incremental
  publication, prior-product restoration, distinct same-name mod origins,
  and preserving a damaged manifest while repairing its publication pointer.
- The injected relationship batch transport failure test passed 1/1. The same
  offset is retried with one owner and the complete 53-owner fixture survives.
- Explicit Retry live was checked with the real 53-resource mainmenu archive.
  Two retries issue two reverse-index requests. Generated coverage reads 53/53,
  with one incomplete owner. The scope regression test passed 1/1.
- Existing Worker lifecycle and native macOS isolation group passed 15/15.
  Native boundary tests passed 1/1 with the general codec guards retained.
- Windows x64 and Linux ARM64 managed cross-builds passed. Their runtime and
  authenticated relationship storage remain NOT TESTED/disabled. Windows
  production Worker remains BLOCKED.

These groups overlap and must not be summed into a unique overall count.
A further damaged-product recovery regression passed after reproducing a
retention error. A rebuild now preserves the rejected manifest and damaged DB,
retains the last healthy recovery product, and returns its recovery location.
The target-independent foundation/recovery subset passed 9/9. A corrupt local
product can be rebuilt explicitly without attempting to parse its unauthenticated
SQLite bytes. Current valid data is authenticated before cumulative copying.
Resources replacement also validates the old current product before choosing
it as the previous version. A damaged current pointer cannot displace an
already healthy previous pointer.

### Full installation and final package results

Validated on 18 November 2026 using the native macOS Steam installation.
The installed source inventory contains 33 Base, 26 EP1 and 10 legacy mod
archives. No real REDmod installation was available for this run. REDmod
origin rules remain covered by the portable contract rather than a physical
REDmod acceptance claim.

| Measurement | Observed result |
| --- | --- |
| Initial local generation | 69/69 origins, 712,067 resources, 58 min 21.48 s |
| Current-origin edges | 5,002,599 |
| Complete / incomplete origins | 50 / 19 |
| Incomplete resource reads | 29,093, with confirmed edges retained |
| Local indexed product | 369,946,624 bytes |
| Initial generation Worker launches | 76, including retirement/retry sessions |
| Initial generation IPC | 146,460,110 response bytes and 598,771 request bytes across 2,871 requests |
| Immediate unchanged update | 908.88 ms, 69 reused, zero launches and zero IPC |
| Unchanged update after restart, with authenticated products ready | 104.31 ms, 69 reused, zero dependency parsing |
| Initial generation sampled peak Desktop / Worker-tree RSS | 375.1 / 1,280.0 MiB |
| Generation peak sampled ps CPU | Desktop 205.2%, Worker tree 603.3%, with one logical core represented by 100% |

The initial build is an explicit foreground maintenance operation. UI dispatch
continues, progress and Cancel remain available, and other busy-guarded commands
wait until maintenance ends. It is not automatic startup work. The whole current
archive is rolled back on cancellation, while earlier completed archives remain
published. A completed source with omitted reads is reused with its incomplete
coverage intact. Selected-source rebuild or Retry live is explicit.

The final targeted packaged-Worker suite passed **37/37**, with zero failures or
skips, including the real native-identity incremental regression.
It copied two real mainmenu archives into disposable fixtures, built both,
replaced only one filesystem object, reopened the Workspace and store, then
verified one rebuild and one reuse. The game's original files were read-only.
The same final suite includes the Resources ZIP/raw DB tests, both directions,
hash-only and LXRS imports, scope, authenticated error recovery, batch retry,
Cancel, A03 generations and A04 paging. Earlier test groups above overlap.

All five incoming results for Herrera mesh hash 2671184550619933470 were
independently re-read through the sandbox Worker. The five owners span
basegame_4_appearance, ep1_1_nightcity and ep1_2_gamedata. Each live import set
contains the target hash and each read reported complete. This checks actual
Base/EP1 edges in addition to the small regression fixture.

### Paired visible-GUI profiling

The accepted Stage 3 package and final candidate were run against the same
69-source inventory and mesh hash. Native device/inode, length, mtime and ctime
of all archives matched before and after the comparison. Both use All Sources.
The sequence opens the mesh, runs incoming, outgoing, repeated incoming and
repeated outgoing, opens a rig, switches the document and performs unchanged
Rescan. Both finish with two intact documents and 69 restored catalogues.

A small external diagnostic startup hook invokes the normal ViewModel commands
on Avalonia's dispatcher. It selects the actual Dependencies tab and observes
the visible ListBox's first realized row at a subsequent frame callback. No
computer-use tools or GUI Test Lab are involved. Callback timing establishes
UI readiness and row realization, not compositor presentation. Cold query means
the first relationship request in a fresh app process after opening the mesh.
OS filesystem caches were not purged. These are single paired observations
with one repeated query per direction, not p50/p95 or WPF parity claims.

| Ordered operation | Stage 3 model / frame callback | Candidate model / frame callback | Worker launches, Stage 3 / candidate |
| --- | --- | --- | --- |
| First Find Using | 18,571.66 / 18,585.28 ms | 672.39 / 682.07 ms | 7 / 0 |
| First Find Uses after incoming query | 2,517.22 / 2,532.93 ms | 57.57 / 74.94 ms | 1 / 0 |
| Repeated Find Using | 2,543.99 / 2,557.12 ms | 19.99 / 32.48 ms | 1 / 0 |
| Repeated Find Uses | 2,451.86 / 2,466.69 ms | 53.54 / 66.61 ms | 1 / 0 |

Stage 3's first reverse query returned Partial with zero matches after scanning
7/69 archives. The candidate returned five independently verified matches,
using exact SQLite evidence for all 69 origins, and retained Partial for omitted
reads elsewhere. Both outgoing queries show the same two origin-preserving
matches. The candidate's four relationship commands issued zero Worker requests
and zero archive IPC. Stage 3's first reverse command received 53,574 IPC bytes.
The catalogue does not contain the dependency graph. The persisted relationship
product provides these additional verified edges.

| Whole instrumented warm-start sequence | Stage 3 | Candidate |
| --- | --- | --- |
| Wall time | 35.91 s | 11.22 s |
| OS child user / system CPU accounting | 72.39 / 5.34 s | 19.14 / 2.37 s |
| Sampled Desktop peak RSS / physical footprint | 466.0 / 526.2 MiB | 466.3 / 536.7 MiB |
| Sampled Worker-tree peak RSS / physical footprint | 1,213.2 / 1,218.8 MiB | 1,142.0 / 1,237.0 MiB |

Memory sampling used ps and the local SDK's proc_pid_rusage v2 layout at 250 ms.
Physical footprint is the macOS accounting metric, not a Windows private-bytes
measurement. OS child CPU accounting includes the diagnostic sampler's ps
subprocesses. The full initial generation has sampled CPU peaks, not a complete
cumulative CPU-time trace. Short peaks can fall between samples.

The final candidate's cold catalogue run observed 69/69 in 41.72 s with 69 Worker
launches and a first realized resource-row frame callback at 2.557 s. Its next
startup observed 69/69 authenticated restores in 2.891 s with zero catalogue
Worker launches. The first realized resource-row callback was 1.118 s. Mods,
All Sources and Game each displayed 100 rows. Payload opens still use the
Worker. The warm sequence's mesh and rig open use two Worker sessions, separate
from the zero-launch relationship lookups.

### Physical owner acceptance of the prior SQLite completion

The procedure below records the earlier local-coverage candidate. Use the
[Resources parity procedure](#physical-owner-acceptance-of-resources-parity)
for the current GUI commands.

The development bundle is at
`artifacts/phase3a/a05-resources-complete-macos-arm64/WolvenKit A05.app`.
An adjacent private `acceptance-profile` contains the prepared metadata and
current local coverage for this Mac. Its Keychain key is not copied. These
metadata files remain subject to authentication and actual archive validation.
Normal app settings are independent of this explicit diagnostic profile.

For the prepared-profile check, launch from the repository root with the same
command on both starts.

```sh
WK_ASSET_BROWSER_PROFILE_SETTINGS="$PWD/artifacts/phase3a/a05-resources-complete-macos-arm64/acceptance-profile" \
  "$PWD/artifacts/phase3a/a05-resources-complete-macos-arm64/WolvenKit A05.app/Contents/MacOS/WolvenKit"
```

1. Restart and confirm 69/69 cache restore. Switch Game, Mods and All Sources.
2. In All Sources search h:2671184550619933470, open the mesh and select
   Dependencies. Find Using should quickly show five matches with explicit
   Partial and 69 SQLite origins. Find Uses should show two matches.
3. Open a rig in a second tab. Switch back, browse properties and perform an
   unchanged Rescan. Check documents, selected resource and tree context.
4. Run Build / update installation relationships. Expect 69 unchanged sources
   and no rebuild. Restart and repeat a dependency query.
5. Exercise Download and install or import the official ZIP/KARK from the menu.
   The completed DB should remain usable offline. Test Cancel/Retry using a
   disposable profile. Previous-product recovery remains available, and can
   legitimately restore an earlier source-coverage state.

For a normal unprepared profile, choose the installation, install Resources
from Relationship Data and explicitly build local relationships once. Historical
Resources rows alone do not establish current native archive coverage. The
long initial live build is a documented setup cost. Existing bounded fallback
remains available before it finishes.

A final package smoke run after the recovery-reporting change again restored
69/69 catalogues, reused 69 relationship origins, preserved two documents through
Rescan and completed without error.

Windows/Linux managed cross-builds passed with zero warnings. Runtime remains
NOT TESTED, authenticated storage is disabled, and Windows production Worker
is BLOCKED. Owner GUI acceptance was open at this checkpoint.
Residual work includes incomplete Reader coverage, runtime/dynamic relationships,
real REDmod acceptance, bounded live fallback limits and orphan maintenance.
A07/A08 and the previously recorded unrelated backlog remain OPEN.

### Physical owner acceptance of Resources parity

**ACCEPTED on macOS ARM64/APFS in the verified scope.** On 27 November 2026,
the owner reported that all **8/8** physical GUI scenarios passed.

To reproduce the documented Resources workflow, use the macOS ARM64 package
and the separate five-archive profile prepared with official Resources 2.3.0.
Open Asset Browser, select **All Sources**, and
search for `h:2671184550619933470`. Right-click the result and choose **Find
files using this**. Expect five primary rows. Double-click a CR2W result and
check the Inspector uses its listed archive.

Repeat the hash search. Choose **Find used files** and expect the single
`4250160790755555453` result from `basegame_4_appearance.archive`. Open it
and verify the Inspector retains that archive identity. Repeat the commands
from the original mesh's Dependencies tab. The result status identifies
WolvenKit Resources. On `h:17346902777860759867` in the mainmenu archive,
**Find used files** should finish with an empty primary list. Quit, reopen
with the same profile, and repeat a lookup offline. **Retry live** exercises
the existing Worker path on demand.

The packaged A05 target suite passed 27/27, the native boundary passed in
Release and under ASan, the native corpus passed 1,025/1,025, and the stock
bundle verifier passed. The separate standard regression suite recorded
184 passed, one existing Inspector failure and 26 skipped.

#### Open backlog

- **Windows and Linux runtime validation.** A05 runtime remains **NOT TESTED**
  on both platforms. [Platform matrix](worker-architecture-history.md)
- **Reload Mods parity.** Pinned WPF uses DynamicData cache slots again after
  removing and re-adding mods. The slot order can change which archive wins a
  duplicate hash. Avalonia uses its fresh-load order.
- **Inspector regression.** `OriginalTwoArchiveCatalogsAndTypedDocumentsWorkWithinUnchangedSandbox`
  fails its `VerifiedNavigationPaths > 0` assertion on the base and parity packages.
- **Cold-catalogue diagnostic.** `MeasuresColdArchiveReadsOnSteamInstallation`
  fails to find the expected cold archive row on the base and parity packages.
- **Full-installation search performance without prepared catalogues.** On
  the 69-archive Steam installation, the first Herrera Find Using took 15.45 s
  with 273 metadata requests and 69 Worker starts. Find Uses took 6.49 s with
  36 metadata requests and 36 starts. Both used Resources for relationships.


### Reproduction and trust boundaries

Use a disposable app profile for generation and retain the normal Steam files
unchanged. Relationship Data exposes Download and install, Import Resources,
Build / update installation relationships, selected-source rebuild and Restore
previous relationship data. Cancel is the existing command cancellation. It
retains previously published origins and the previous Resources product.
Retry live on the dependency panel invalidates only the scoped in-memory
relationship results before invoking the original bounded Worker route.

The catalogue cache and relationship products use separate authentication
keys. A SQLite answer supplies relationship evidence, never a pathname grant.
The official fixed release is authenticated by pinned sizes and SHA-256 before
native decode and by the decoded DB digest before SQLite prepares it. Its
large decoder entry executes in the host preparation path with serialized
admission. The measured file-backed/native allocation budget is recorded
above. This admission is independent of the general untrusted game-payload
codec. SQLite preparation is asynchronous and uses file-backed temporary work.
It does not allocate the released DB as one managed array. The archive Worker
retains its existing decoder limits, one archive grant and process-tree cap.

```mermaid
flowchart LR
  R["Official pinned release"] --> H["Bounded streaming download and SHA-256"]
  H --> K["Verified private KARK staging"]
  K --> D["Fixed-release guarded native decode and file mapping"]
  D --> V["Raw digest, SQLite schema and reverse index"]
  W["Single-archive sandbox Worker"] --> B["Validated bounded import batches"]
  B --> L["Exact source-version local relationships"]
  V --> P["Authenticated published product"]
  L --> P
  P --> Q["A05 relationship queries and current catalogue mapping"]
  Q --> G["Worker validation before actual payload access"]
```

When updating the release, keep the native profile, managed envelope, hashes,
DB schema and this decision synchronized. When changing import extraction,
bump RelationshipReaderVersion. Unknown or partial coverage must continue
through the existing fallback or an explicit Partial result. Future platform
adapters must establish authenticated storage and file identity independently.


### Implementation entry points

- [Resources decoder](../../src/WolvenKit.Relationships/ResourcesKarkDecoder.cs)
  owns fixed-release admission and file mappings.
- [Resources lifecycle](../../src/WolvenKit.Relationships/RelationshipSnapshotStore.Resources.cs)
  composes download, verified extraction, decode and indexed publication.
- [Snapshot store](../../src/WolvenKit.Relationships/RelationshipSnapshotStore.cs)
  authenticates products, protects prior recovery versions and preserves damage.
- [Installation generation](../../src/WolvenKit.Relationships/RelationshipSnapshotStore.Generation.cs)
  handles persistent reuse and independent source commits.
- [Workspace generation](../../src/WolvenKit.Application/ArchiveWorkspace.Relationships.cs)
  verifies Worker batches against the current catalogue and source versions.
- [Archive reader](../../src/WolvenKit.Adapters/ArchiveSession.cs)
  implements bounded import batches and the no-buffer import-table path.
- [Desktop commands](../../src/WolvenKit.Desktop/MainWindow.Relationships.cs)
  bind download, local import, rebuild/update, retry and recovery to the existing UI.
- [Database regressions](../../tests/WolvenKit.Tests/RelationshipDatabaseTests.cs)
  and `Worker integration regressions` (removed historical file)
  exercise the same production services.


For targeted test reproduction, build the macOS package, set WK_TEST_WORKER to
its Worker DLL, WK_GAME_ROOT to the canonical archive/Mac directory,
WK_TEST_A04_ARCHIVE to the generated phase3a-large.archive fixture,
WK_TEST_RESOURCES_ZIP/DB to the verified release copies and
WK_TEST_RESOURCES_CODEC to the packaged libwkcodec.dylib. Use canonical paths
with no symlink components. Run from the repository root.

```sh
dotnet test tests/WolvenKit.Tests --no-restore \
  -p:WolvenKitMacSupervisor="/absolute/bundle/Contents/MacOS/wk-macos-supervisor" \
  --filter 'FullyQualifiedName~RelationshipDatabaseTests|FullyQualifiedName~WorkerIntegrationTests.A05|FullyQualifiedName~DependencyPreparationTests'
ctest --test-dir artifacts/build/native -R boundary --output-on-failure
```

Local measurement traces, query counters, source-identity comparison and
profiling hook sources accompany the development bundle in its validation
folder. They contain this machine's canonical paths and require an authorized
installation. They are diagnostic inputs, not an application runtime dependency.
