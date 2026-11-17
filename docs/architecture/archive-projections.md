# Asset Browser archive projections

Stage 1 persists metadata produced by the existing archive Reader. The Desktop uses the
same CatalogIndex for search and virtual folders whether the projection comes from the
current sandbox Worker or from a previous session's authenticated snapshot. Reader and
classification semantics follow the pinned upstream revision
`c6065b22f70cb0a53913f5440d112ab1b7dd00a4`.

## Data flow and ownership

```text
Desktop ── current installation / manual registrations ──> ArchiveWorkspace
                                                           │
                         folders, search, pages <── CatalogIndex
                                                           ▲
                                    one bounded projection per registered archive version
                                             ╱                         ╲
          local cache (untrusted bytes) ─── HMAC                     WorkerClient
                 Keychain key ─────────────────┘                     existing IPC
                                                                          │
                  archive identity checked on host            ArchiveSession / Reader
                                                                          │
                                                                 one granted archive
```

The Desktop creates the store once for the main application window. ArchiveWorkspace owns archive generations,
scope order and the live projections. CatalogIndex normalizes virtual names and implements
existing search, filtering and paging. The Worker alone opens an archive for parsing and
reads resource payloads. The cache does not contain game payload, a file grant, archive
registration, active installation, or a cross-archive precedence result.

- **First use or miss.** ArchiveWorkspace checks source identity, requests bounded
  ReadCatalogProjection pages over existing IPC, verifies page ranges and entries, builds
  one CatalogIndex, and saves the valid rows. Structural index failures prevent publication.
  Individual type probes can remain unresolved. The original classification rules and
  TypeUnresolved status carry through the projection.
- **Next launch.** Discovery still uses the actual registered paths. A projection is read on
  demand for the first page and one archive at a time in the background. A successful
  restore builds the same CatalogIndex. The workspace publishes it only if the generation,
  archive version and cancellation checks succeed. It retains that index and its rows. The
  decoding array and initial Worker pages are temporary, and may overlap with index
  construction before collection.
- **Navigation.** Ready metadata-only pages, search, folder browsing and an unchanged
  Rescan use host indexes. Game and Mods retain scope and precedence computed after
  filtering. All Sources retains the archive+hash identity of every matching source.
- **Opening.** A selected row carries its observed archive version. ArchiveWorkspace
  resolves the path from current registrations, checks the version and asks Worker to open
  the selected hash. For a restored row it compares the Worker-returned normalized depot
  name with the selection and discards the snapshot on a mismatch. A previously checked
  A03 read-only document remains usable as its local snapshot. Scope-wide dependency
  resolution checks live Worker candidates when an archive has no current-session
  projection. Future extraction and A08 must use a live Worker check. Stage 1 adds no
  payload-export operation.

See [archive acquisition and validation](../../src/WolvenKit.Application/ArchiveWorkspace.Catalog.cs),
[document and scope resolution](../../src/WolvenKit.Application/ArchiveWorkspace.cs)
and [Worker protocol](overview.md#7-worker-process-and-ipc).

## Snapshot format and security

Each registered path hashes to a filename in the app-local archive-projections directory.
A file contains a 40-byte header, rows and a 32-byte HMAC-SHA256 tag. Integer fields are
little endian.

| Part | Layout |
| --- | --- |
| Header | Four-byte magic WKP1, 32-byte SHA-256 binding of deployment fingerprint plus registered path and source version, signed 32-bit row count. |
| Row | uint64 hash, int64 metadata size, uint16 UTF-8 name length, uint16 UTF-8 extension length, one TypeUnresolved byte, then the UTF-8 bytes. |
| Trailer | HMAC-SHA256 over the header and every row in their serialized order. |

The deployment fingerprint covers CatalogIndex's Contracts module identity and the
bundled WolvenKit Reader/Worker assemblies and native dylibs. Embedded dictionaries and
GuessFileType are tracked through their providing assembly. A developer changing a field's
wire semantics must bump the magic, and a developer changing classification inputs must
ensure those inputs are reflected in the deployment fingerprint. Growing the set of known
resource types requires no new record kind. Persist their real extension and unresolved
state using the existing fields.

The macOS ARM64 adapter uses a random 256-bit generic-password secret in the user's
file-based Keychain. It suppresses Keychain interaction during the call, restores the
previous setting, and retains the key in memory for that store. Startup retrieves it once
on the normal hit path. An absent item is created and read back; a locked or inaccessible
item disables the store for that window. The Keychain and its access control are the trust
boundary for the tag. A modified file and a recomputed public checksum are insufficient
to produce a valid tag. This model does not cover compromise of the Desktop process,
its executable deployment or a key independently read or replaced in Keychain. Moving
or re-signing a development bundle may change Keychain access. In that case fallback is
to Worker in the new location. See [Apple's macOS Keychain implementations](https://developer.apple.com/documentation/technotes/tn3137-on-mac-keychains?changes=latest_ma_8).

Reading opens a regular APFS snapshot without following a final symlink. It checks
file length, header, identity and plausible count first. A bounded buffered pass verifies
the HMAC before allocating entries. A second pass checks exact byte boundaries,
strict UTF-8, lengths, duplicate hashes and aggregate size while authenticating the
bytes actually decoded. The comparison uses fixed-time equality. Truncation, an unknown
format, stale identity, malformed rows, unavailable key and authentication failure
produce a cache miss or a disabled store. Source cancellation remains cancellation.

| Limit | Stage 1 |
| --- | --- |
| Total workspace projection estimate | 256 MiB using 96 + 2 × name characters per row; process RSS includes other allocations. |
| Snapshot rows | At most floor(256 MiB / 96), also constrained by file size and remaining workspace budget. |
| Strings | 4,096 name characters and 64 extension characters, with bounded UTF-8 before decoding. |
| File and managed disk quota | 64 MiB per file, 256 MiB for recognized snapshots plus the pending write. |
| Existing Worker boundary | One registered file grant, 16 MiB maximum frame, 2 GiB Worker process-tree cap. |

A writer takes the cache-directory writer lease. It can remove matching staging files
left by a previous writer under that lease and evict oldest recognized snapshots to fit
the quota. Then it writes exclusively to a random staging name adjacent to the
destination, flushes the completed file and publishes by same-volume rename with overwrite.
A reader sees the previous complete file or the new complete file and still authenticates
it. Cancellation deletes the writer's staging path; the previous destination is held until
publication. This data is reproducible. Sudden power loss is not a durability guarantee;
a missing or damaged snapshot is rebuilt the next time it is needed.

## Source version and platforms

See the [platform validation matrix](../building/worker-platforms.md#asset-browser-disk-cache-stage-1).

- **macOS ARM64/APFS.** Hold a no-follow handle to a regular source file; check the
  file-system type, compare device, inode, length, mtime and ctime from fstat with the
  observed pathname version before and after projection work. A changed generation
  prevents a stale publication. Version is a native local change detector rather than
  a full content cryptographic digest. The Worker revalidates the resource for payload
  operations. Supported scope is a local workspace where the user and OS control the
  application deployment and cache directory. These observations do not authorize any
  process to read a path stored in a snapshot.
- **Windows.** Persistent restore disabled. NTFS needs a tested handle-based version and
  reparse contract plus an authenticated per-user credential provider. Existing production
  Worker fail-closed remains independent. Stage 1 Windows runtime is NOT TESTED.
- **Linux.** Persistent restore disabled. Requires a verified native file and mount identity,
  supported local filesystem change semantics and a credential mechanism that works in
  the supported desktop environment. Stage 1 Linux runtime is NOT TESTED.

A single registered pathname owns one snapshot; aliases can cause independent misses. Time-based snapshot freshness makes no
claim against privileged alteration of native metadata. Archived metadata can become
outdated immediately after a filesystem check; the check is repeated at resource use.

## Performance and diagnosis

One macOS 27.0 ARM64 run, native Steam Cyberpunk 2077 with 69 sources, on APFS. Cold
means no projections on disk and a new Desktop; OS page cache was not flushed. Warm
means another process using the same installation and cache. The first page measurement
comes from an actual Avalonia window with 100 resources and its first row realized,
sampled at the second animation-frame callback. The external launcher observed those
markers at 2.38 s and 1.04 s respectively. Neither timestamp is a compositor presentation
trace. RSS sampling interval was approximately 100 ms.

| Metric | R1/R2 baseline | Stage 1 cold | Stage 1 warm |
| --- | ---: | ---: | ---: |
| First GUI page | No equivalent sample | 2.36 s | 0.98 s |
| Full index | 55.37 s (Workspace probe) | 41.87 s (Desktop process) | 2.33 s (Desktop process) |
| Worker launches | 69 | 69 | 0 |
| Catalog requests | Not counted in baseline | 740 | 0 |
| Peak Desktop RSS | 383.25 MiB at end of headless probe | 423.62 MiB | 417.88 MiB |
| Peak Worker tree RSS | 338.86 MiB | 340.16 MiB | 0 MiB |
| Cumulative managed allocations at scan completion | Not sampled | 634.12 MiB | 297.19 MiB |
| Largest reported GC heap snapshot during scan | Not sampled | 315.57 MiB | 252.84 MiB |
| Projection files | Not supported | 69, 74.69 MiB | 69, 74.69 MiB |

Cumulative allocations are not peak live managed memory. Peak RSS includes native and
managed memory. The baseline and Desktop measurements have different instrumentation,
so the cold scan difference is not attributable to Stage 1. No equivalent upstream WPF
measurement exists. [Stage 2](hash-service-performance.md#stage-2-implementation-and-validation)
reduces A05 initialization and binds the changed embedded implementation through
the existing deployment fingerprint. Stage 2 is accepted in the verified macOS ARM64/APFS scope. Stage 3
[foreground/background scheduling](worker-scheduling.md#stage-3-scheduling-contract) is accepted for Checkpoints 1–3 on macOS ARM64/APFS.

To reproduce, [build the macOS bundle](../building/macos-arm64.md) and use the production
launcher. In a terminal, from the repository root:

```sh
game="$HOME/Library/Application Support/Steam/steamapps/common/Cyberpunk 2077"
app="/absolute/path/to/WolvenKit.app"
WK_TEST_ASSET_INSTALLATION="$game" WK_GAME_ROOT="$game/archive/Mac" \
WK_TEST_WORKER="$app/Contents/MacOS/worker/WolvenKit.Worker.dll" \
dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release \
  -p:WolvenKitMacSupervisor="$app/Contents/MacOS/wk-macos-supervisor" \
  --filter 'FullyQualifiedName~ArchiveProjectionStore|FullyQualifiedName~AssetBrowserScope|FullyQualifiedName~AssetBrowserIntegration|FullyQualifiedName~A03DocumentIds|FullyQualifiedName~WorkbenchTests|FullyQualifiedName~InstallationTests|FullyQualifiedName~DependencyBoundary'
```

For Desktop profiling, create a temporary settings directory, copy an existing
game-installation.json into it, then launch the real application twice with the same
directory. Leave the normal app settings and installation untouched. Wait for
`Complete · 69/69 archives indexed` before closing the first process.

```sh
profile="$(mktemp -d)"
cp "$HOME/Library/Application Support/WolvenKit.Avalonia/game-installation.json" "$profile/"
WK_ASSET_BROWSER_PROFILE=1 WK_ASSET_BROWSER_PROFILE_SETTINGS="$profile" \
  "$app/Contents/MacOS/WolvenKit" 2>"$profile/cold.log"
WK_ASSET_BROWSER_PROFILE=1 WK_ASSET_BROWSER_PROFILE_SETTINGS="$profile" \
  "$app/Contents/MacOS/WolvenKit" 2>"$profile/warm.log"
du -sh "$profile/archive-projections"
```

The logs contain `projection key status`, `projection hit/miss/saved`, Worker starts
and requests, first-page and user-initiated search/folder frame ticks and index-completion
allocations. Log lines contain no key bytes. For byte-accurate IPC instrumentation count
stdout bytes including the four-byte prefix using a wrapper around the regular sandbox
session stream. Count just catalogization bytes before opening a document. Sample
Desktop and descendant process RSS with `ps`; keep both phase windows separate.
The [existing Worker integration tests](../../tests/WolvenKit.Tests/WorkerIntegrationTests.cs)
show how to wrap the production sandbox stream for measurement.

For manual acceptance, on warm startup open Herrera meshes and rig folders; try Game,
Mods and All Sources, then open fx_cutout.mesh and
v_sport1_herrera_outlaw_01__basic_01.rig. Verify the Worker starts only for payload
or other Worker-only actions. Exercise Cancel, unchanged Rescan and a second tab. Use
disposable archive copies and an isolated profile for corrupt/changed inputs.

### Real-Worker equivalence and navigation measurements

In a separate Workspace probe on the same installation, cold catalogue ingestion took
38.24 s with 69 starts and 127,819,395 response bytes including frame headers
(121.90 MiB). Warm ingestion took 0.82 s with no Worker starts or bytes. All 69
archives matched by SHA-256 over their ordered normalized row sequences, including
hash, name, size, extension and TypeUnresolved. The probe retained the hashes of
the cold catalogues for comparison and discarded their indexes before the warm
Workspace started. A warm Game .mesh search returned 100 rows in 15.43 ms;
20 alternating Herrera folder queries measured 0.10 ms p50 and 1.79 ms p95.
Mods, All Sources and unchanged Rescan used zero Worker starts. These are Workspace
measurements. No pointer-to-render claim is made for those operations.

After restore the real Worker opened Herrera's fx_cutout.mesh (CMesh, 2.98 s) and
v_sport1_herrera_outlaw_01__basic_01.rig (animRig, 2.89 s), one Worker start each.
Both A03 document snapshots remained open. Targeted unit and integration tests
on macOS passed 30/30, including native path replacement and removal, cache
corruption and forgery, cancellation regressions and a real Worker declining a
test-authenticated row whose depot name disagreed with the actual resource.

## Maintenance checks

Preserve source version/generation checks at publication, source-order filtering and
archive+hash identities. Keep immutable published indexes and A03's independent local
document snapshots. If changing Reader, Worker or CatalogIndex, run the filtered tests
above, use the same package fingerprint for both sides of a cold/warm comparison, and
compare normalized rows including size, path, extension and TypeUnresolved. Check
that a cache tamper with a recomputed checksum still falls back, and that payload gates
are independent of metadata availability. Do not interpret a catalog hit as proof of
successful decompression or a platform sandbox pass.

Design decisions are recorded in the [ADR index](adr/README.md).

## Stage 1 acceptance history

1. **Architecture approved.** Keep the existing ArchiveWorkspace/CatalogIndex and
   single-archive Worker grant. Authenticate disk metadata separately and verify payload
   operations through the Worker.
2. **IMPLEMENTED.** macOS ARM64/APFS passed 30 targeted tests. The real-game probe matched
   all 69 catalogues, and GUI startup measurements were recorded separately from the
   paired Workspace runs.
3. **ACCEPTED.** The owner reported five physical GUI passes on macOS ARM64/APFS.

| Owner scenario | Result |
| --- | --- |
| Restart and restore all 69 catalogues from disk cache | PASS |
| Show Game promptly, without the previously observed long Loading state | PASS |
| Switch Game / Mods / All Sources and browse Herrera Outlaw | PASS |
| Open a mesh and a rig in two tabs through the existing Worker | PASS |
| Rescan the unchanged installation and retain the tree, selection and open documents | PASS |

The acceptance covers the reported macOS scenarios. The existing Keychain fallback,
APFS identity checks, and live Worker validation for payload still apply. Windows/Linux
disk-cache runtime is **NOT TESTED** and disabled. Windows production Worker is
**BLOCKED**. A07 and A08 remain **OPEN** for uncovered functionality. Stage 2
(HashService) was subsequently accepted on macOS ARM64/APFS. Stage 3 scheduling is **ACCEPTED** on macOS ARM64/APFS for Checkpoints 1–3.

See the [validation report](../../../agent-workspace/reports/ASSET_BROWSER_READER_PARITY_VALIDATION.md#worker-performance-parity--stage-1)
and [roadmap](../roadmap.md#asset-browser-performance).
