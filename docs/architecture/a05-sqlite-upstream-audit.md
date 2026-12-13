# A05 SQLite and WolvenKit Resources upstream audit

**Status** — upstream audit retained as evidence. The authorized integration
is tracked in [Relationship snapshots](relationship-snapshots.md) and retains the live Worker path. The pinned WolvenKit revision is
`c6065b22f70cb0a53913f5440d112ab1b7dd00a4`. This document distinguishes
**CONFIRMED** source or artifact evidence, **INFERRED** consequences,
**UNKNOWN** gaps, and **N/A** cases outside a component's contract.
Experimental timings are marked separately from WPF and Avalonia GUI timings.

## Executive summary

- The upstream generator exists. It is an opt-in Windows game-backed utility,
  with a CR2W information dump followed by three database test methods. The
  Resources repository releases a prebuilt KARK payload. The application
  decompresses it into one app-data SQLite file. The audit can prove the
  checked-in generation algorithm and the published packaging process. The
  exact input build, generator revision and completeness of the release run
  require independent evidence. [Generator][generate] · [Release workflow][release-ci]
- Context commands have opposite directions. **Find Uses** reads outgoing
  edges for a selected archive name, source kind and hash. **Find Using**
  finds incoming edges by target hash and then loses the origin of the matched
  file when rejoining by hash. Both map to currently loaded archive files.
  Neither command scans installed mods for new edges. [WPF commands][wpf]
- Textual `using:` and `used_by:` are dormant in the pinned WPF revision.
  Their parser reads the wrong capture and tests an unrelated operand. The
  predicate switch has no dependency cases. Avalonia's working textual
  operators are a deliberate contract to preserve. [Parser][wpf-parser] · [Predicate switch][wpf-predicate]
- A database row identifies a historical relationship. The archive catalogue
  identifies a current resource candidate. A match on hash alone cannot prove
  that the candidate has the historical relationship. A snapshot accelerator
  needs an explicit coverage decision and the existing live Worker path.
  [Database model][model] · [A05 resolution][a05]

## 1. Scope and component inventory

The inventory combined recursive tracked-tree searches for SQLite/EF, filenames,
SQL APIs, migrations, plugin and relationship symbols with reverse references
to construction, DI, generated commands, updater workflows and archive consumer
paths. The evidence appendix records the main entry points. The pinned tree
contains no `red.db` or `red.kark` artifact and no application EF migration for
this store. The database context is constructed explicitly in the two commands
and the utility. The writable model is reached through `EnsureDeleted` and
`EnsureCreated` in the utility. The desktop registers the plugin service, not a
database context. [Context][model] · [DI][di] · [Generator][generate]

| Owner and entry | Inputs and downstream behavior | Effect and platform |
| --- | --- | --- |
| `GameUnitTest.Setup`, utility DI | `CP77_DIR` at Windows user environment scope or utility `appsettings.json`; Oodle, HashService, ArchiveManager and the game EXE path | Loads game archive metadata; registers TweakDB service for utility host, with the shown TweakDB load commented out. Windows layout and codec assumptions. [Setup][setup] |
| `DumpInfo.DumpStrings` | ArchiveManager → archive extraction to memory → CR2WReader data-collection mode → supported nested readers | Parallel JSON per source/archive/hash in `_CR2WTestResults/infodump`; skips existing JSON; failure log. Windows `archive\pc` path matching. [Dump][dump] |
| `RedDatabase.aGenerateDB/bGetAllFiles/cCompress` | Game archives plus JSON → EF model → SQLite bulk inserts → RedBuffer/Oodle | Resets the app-data DB, seeds it, emits KARK in the test results folder. The normal app never calls this workflow. [Generator][generate] |
| `RedDBContext`, three entity classes | ApplicationData path, `UseSqlite`, EF model | Context per query; constructor may create the directory. EF/SQLite logic is platform-neutral, the WPF caller and current deployment are Windows-specific. [Context][model] · [Entities][entity] |
| `PluginService`, `EPlugin`, settings, plugin row and tool page | Startup → per-game JSON → generated Install/Remove/Sync commands → GitHub/Octokit → ZIP → KARK → global DB | Uses game root and user app data. Sync checks version; installation is an explicit plugin action. Uninstall uses recorded file paths. [Registration][di] · [App startup][startup] · [Plugin enum][plugin-id] · [Plugin row][plugin-row] · [Sync][plugin-page] |
| `AssetBrowserView`, `AssetBrowserViewModel`, `RedFileViewModel` | WPF command bindings → generated RelayCommand → EF async query → DynamicData → view's `RightItems` | Two application context consumers. Archive snapshot used for display and later normal asset commands. [XAML][xaml] · [Binding][binding] · [Queries][wpf] · [Row identity][row] |
| Common, CLI, WPF, App, Modkit, functional/unit projects, utility | Central EF package 9.0.2, Tools 9.0.2, explicit native package where declared, BulkExtensions SQLite 8.1.2 in Utility | References alone do not establish a relationship consumer. [Common][common-project] · [App][app-project] · [CLI][cli-project] · [Modkit][modkit-project] · [Functional tests][functional-project] · [Unit tests][unit-project]. The EF imports in FileSystemModel, PrimitiveConverter and MaterialExtractor do not provide another relationship reader. [Packages][versions] · [Project references][projects] |
| WPF release and test workflows | App binaries and standard tests | No tracked DB seed, migration, utility invocation or plugin payload copy found in this release/test path. The Resources workflow packages its tracked KARK. [App build][app-build] · [Test CI][test-ci] · [Release workflow][release-ci] |

### Similar names and adjacent consumers

- `tweakdb.bin` and `tweakdb_ep1.bin` use RED4 TweakDB, with a separate
  parser, inputs, hash/name dictionary and UI. Embedded hash KARKs, imported
  hash caches and runtime resource pools resolve labels. They can affect
  collector coverage and visible names, but contain no SQLite relationship
  table. `cook.db` is a Witcher 3 cook artifact handled by Tw3Controller.
  [TweakDB load][tweaks] · [HashService][hashes] · [Witcher cook][witcher]
- WolvenKit Resources also publishes WScript examples/helpers and RED type
  templates through separate GitHub Pages ZIP and checksum paths. The
  application downloads those through AppViewModel and the template helper.
  ArchiveXL validation scripts and project/mod file scans are separate
  consumers. They do not write this relationship database. In particular,
  `LoadModArchive(analyzeFiles: true)` extracts each mod resource, reads
  CR2W headers and calls `info.GetImports()`, then discards the returned
  list. That separate scan can surface import names and warnings and has
  its own ignore/force-rescan policy. It never seeds the SQLite edges.
  [Mod import scan][mod-import-scan] Replacing the A05
  provider should leave scripts, templates, and archive discovery alone.
  [Pages workflow][pages-ci] · [Scripts update][scripts] · [Template update][templates] · [Mod loading][archive-mod]
- The context commands consult the plugin manifest through `IsInstalled`.
  There is no lookup of a plugin assembly through reflection and no EF
  migration, runtime seed or CLI relationship query found by the reverse
  trace. CommunityToolkit generates commands from attributes, DynamicData
  provides the reactive mapping, EF constructs the model from explicit
  entities, navigations and conventions. [Context][model] · [Plugin gate][plugin-gate] · [Bindings][binding]

## 2. Source lineage through publication

```mermaid
flowchart LR
  G["Configured PC game: Base and EP1 archives"] --> R["ArchiveManager + Oodle + CR2WReader"]
  R --> J["Per-archive, per-hash JSON info dumps"]
  J --> S["Seed Archives, Files and RedFileUse in SQLite"]
  G --> S
  S --> K["red.kark: KARK + uint32 raw size + compressed SQLite"]
  K -. "Manual provenance gap" .-> T["Tracked Resources red.kark"]
  T --> Z["Tag-triggered resourcesV2 ZIP release"]
  Z --> P["PluginService download, extraction and decompression"]
  P --> D["Shared app-data red.db"]
  D --> Q["Two WPF EF queries"]
  A["Live in-memory archive manager"] --> V["Hash mapping / Asset Browser rows"]
  Q --> V
```

1. `GameUnitTest.Setup` loads the local game's archive manager. Base and EP1
   are loaded from separate PC directories. The dump classifies each archive
   by its absolute directory and uses its leaf name as the next component.
   The parser extracts CR2W and defaults to parsing buffers. Recognized buffer
   readers implementing `IDataCollector` propagate data, including nested
   package, list and wrapper readers. Dump JSON has raw owner hash, filename,
   imports, numeric import hashes, buffers and other collected strings.
   Existing dump JSON is reused by pathname without a build fingerprint.
   Non-CR2W/unsupported return codes do not write rows. Exceptions go into a
   failure list, with no failure threshold in the generator. [Archive loading][archive-base] · [Dump][dump] · [CR2W][cr2w] · [Buffer readers][buffers] · [Collection][collection]
2. `aGenerateDB` deletes and creates `red.db`, then inserts game archives in
   reverse enumeration order. `bGetAllFiles` reads only source folders
   `content` and `ep1`, joins each archive by its name plus source, emits a
   `Files` row for every entry even when there is no dump, and deduplicates
   string-based imports recursively with `HashSet<ulong>` and FNV1a64.
   It inserts file IDs and then edges in a transaction. Missing archive
   info can fail the build, while an absent resource dump looks like zero
   edges. **The dump serializes `ImportHashs`, but this generator traverses
   only `Imports` and `Buffers`.** Unresolved hash-only package imports can
   disappear even when the reader observed them. There is no generator
   completeness manifest in the algorithm. [Generator][generate] · [Package imports][package-imports] · [Collection][collection]
3. The utility compresses the whole DB using `RedBuffer.GetCompressedBytes`
   with Oodle Optimal5. Runtime uses KARK magic and little-endian uint32
   unpacked size and writes an app-data file. The plugin uses the published
   payload and does not regenerate from installed game archives. No checked-in
   task connects the database utility to release CI. An after-the-fact version
   label or a match of the published DB schema cannot establish which exact
   CR2W build generated every relationship. [Compression][oodle] · [Generator][generate] · [Release workflow][release-ci]
4. The release series visible through GitHub includes 1.6.x, 2.0.0, 2.11.0,
   2.12.0, 2.2.0 and 2.3.0. The split to the `resourcesV2-*.zip` naming is
   visible from 2.0.0. Git history attributes the first KARK commit to `rfuzzo` and the subsequent
   updates through 2.3.0 to `seberoth`, including an untagged December 2023
   update. Commit attribution does not identify the generation operator.
   GitHub published 2.3.0 on
   2025-07-20 under `github-actions[bot]`, tag target
   `3d6308d0d887eabbebcf44227dae9a81310c0363`. Resources main checked at
   `84c59b46b7366826cd5c8a05eb48764368246fde`. The plugin follows GitHub's
   latest release rather than pinning an asset in the WolvenKit source.
   The observable release is therefore an audited candidate for the pinned
   app, and user installations can carry older/manual copies. The Actions
   API returned no retained workflow run for the 2.3.0 commit in this audit,
   so exact action SHAs and hosted runner image for that publication remain
   UNKNOWN. The workflow itself specifies actions/checkout@v4 and
   softprops/action-gh-release@v1 on windows-2022. [Actions run lookup][actions-run]
   [Release list][releases] · [2.3.0][release] · [Binary history][kark-history]

## 3. Installation, initialization and failure lifecycle

- App startup calls `PluginService.Init`. It requires a valid game root,
  builds a path under `<game>/tools/wolvenkit/wolvenkit-resources` and reads
  `<game>/tools/wolvenkit_plugins.json`. The manifest contains plugin ID,
  version and file paths. `IsInstalled` checks the recorded version only.
  A standalone DB in app data can still produce a missing-plugin prompt.
  The normal DB reader uses
  `ApplicationData/REDModding/WolvenKit/red.db` scoped to the user, rather
  than to a game installation. [Startup][startup] · [Manifest][plugin-init] · [Plugin gate][plugin-gate] · [DB path][model]
- Installer requests GitHub `/releases/latest`, derives an expected temporary
  ZIP name from the redirected tag, and for a cache miss uses Octokit
  `GetLatest` and the first matching asset's download URL. Existing temp
  ZIPs are reused by pathname. The request for latest happens before that
  reuse, so an offline first install does not use the temp ZIP automatically.
  Installed queries need no network. Sync compares tag text with stored
  version. Install or Update follows the plugin row command to the same
  installer. No game build detection or database version handshake runs
  in either command. [Installer][plugin-install] · [GitHub URL][plugin-url] · [Plugin row][plugin-row]
- Extraction overwrites files. A compressed-file SHA-512 is compared with
  `ReddbHash` in app settings to decide whether to decompress. It is a
  change detector, with no expected publisher digest, schema check or DB
  integrity check. A replaced or damaged DB with the same recorded KARK
  hash can survive Install/Update. The Latest-state Reinstall command first
  requests removal, then downloads/installs, subject to deletion succeeding. The app writes the DB and manifest directly.
  Extraction failure logs and clears the returned file list. Prior writes
  may remain. Download/decompression errors can escape, and recorded or
  temporary files may be left over. Uninstall removes the recorded paths,
  including the shared DB, and clears the current game's manifest entry.
  [InstallResources][plugin-kark] · [Extraction][plugin-extract] · [Uninstall and manifest write][plugin-remove]
- `UseSqlite("Data Source=…")` leaves read/write-create behavior to the
  provider. Each command creates/disposes its own context and has ordinary
  provider connection lifetime. The pinned commands supply no custom
  cancellation, deadline or concurrency control. The Mac EF trace had a
  provider default CommandTimeout of 30 s. There is no explicit read-only
  mode, WAL override, schema check, or old-version fallback in these paths. Missing,
  locked and malformed databases reach the generic query-error handling
  when the plugin passes the manifest check. Opening a SQLite header is
  insufficient. [Context][model] · [Microsoft.Data.Sqlite flags][sqlite-flags] · [Commands][wpf]

## 4. ORM and relationship identity

```mermaid
erDiagram
  Archives ||--o{ Files : "ArchiveId"
  Files ||--o{ RedFileUse : "RedFileId"
  Archives {
    INTEGER Id PK
    TEXT Name UK
    TEXT Source UK
  }
  Files {
    INTEGER Id PK
    INTEGER ArchiveId FK
    INTEGER Hash UK
  }
  RedFileUse {
    INTEGER RedFileId PK, FK
    INTEGER Hash PK
  }
```

`Archives` has unique `(Name,Source)`. `Files` has unique
`(ArchiveId,Hash)`. Edge identity is `(RedFileId,Hash)`; target hash has no
FK to `Files`. This supports identical file hashes in different archive
origins and edges pointing at absent targets. The ORM's ulong hash uses a
signed SQLite integer representation in the audited release. Compare equality
using the same 64-bit bit pattern, including hashes above `Int64.MaxValue`.
The model has no depot path, OS layout, game version, archive fingerprint,
per-file coverage status, or edge kind/flags. The archive `Source` property
is nullable in the CLR model. The published DDL and index arrangements below
govern the artifact. [Context][model] · [Entity classes][entity]

### Published artifact 2.3.0

| Item | Measured value |
| --- | --- |
| GitHub release asset | ID 274652257, `resourcesV2-2.3.0.zip`, 88,370,307 bytes, one entry |
| ZIP SHA-256, matched GitHub API | `38b1da698f9d381f1fd57ddf08b6762d5a2dd038d6ad2e719d0d4a6728c996ed` |
| KARK entry | 90,147,833 bytes, CRC32 `f13a7915`, SHA-256 `b5bb324b738d6eef4d6e7482f9271ad549fa8d71947314655d74c84023b9fa5d` |
| Decoded SQLite | 437,616,640 bytes, SHA-256 `53c79a6fafea391e4b2a80789b14aa4f432b81037088251560b00bbcb85cf637` |
| Header and metadata | 4,096-byte pages, 106,840 pages, freelist 0. `schema_version=7`, `user_version=0`, `application_id=0`, immutable connection reports DELETE. The bytes at offsets 18/19 are both 2 (WAL format), and header SQLite writer version is 3.46.1 |
| Tables | `Archives`, `Files`, `RedFileUse`; internal `sqlite_sequence`, `sqlite_stat1`, `sqlite_stat4`. No views or migration-history table. |
| Actual column constraints | `Archives.Id` and `Files.Id` INTEGER NOT NULL AUTOINCREMENT PK; archive Name TEXT NOT NULL and Source nullable TEXT; remaining three domain fields and archive FK INTEGER NOT NULL. SQLite DDL does not enforce the CLR model's 255-character name limit. |
| Relationships and indexes | Both owner FKs are CASCADE. Unique indexes `IX_Archives_Name_Source` and `IX_Files_ArchiveId_Hash`; autoindex on `RedFileUse(RedFileId,Hash)`. No index starting with target hash. |
| Integrity | On the 2.3.0 read-only copy, `integrity_check=ok`; `foreign_key_check` produced zero rows. Semantic completeness is independent. |

| Group | Archives | File rows | Source files with edges | Edges |
| --- | ---: | ---: | ---: | ---: |
| Base | 42 | 1,363,759 | 263,813 | 5,471,092 |
| EP1 | 35 | 392,805 | 74,743 | 3,331,477 |
| Total | 77 | 1,756,564 | 338,556 | 8,802,569 |

The artifact contains 39,058 distinct duplicated file hashes across archives.
The maximum multiplicity is two. There are 878,799 file rows with a negative
SQLite signed hash, 788 self-edges and zero zero-hash file or edge rows.
429,325 edge rows target hashes absent from the entire Files table. These
are logical missing targets permitted by the schema. Physical owner FK checks
still pass. SQL counts are on 2.3.0, with code and reproduction in [the appendix](#appendix-source-evidence-and-reproduction).

## 5. WPF call graphs and SQL semantics

```mermaid
flowchart TB
  UI["Asset Browser context menu on right-hand row"] --> C["ReactiveUI BindCommand → generated CommunityToolkit command"]
  C --> P["PluginService.IsInstalled → prompt / Plugins page if missing"]
  P --> F["FindUses: selected name + source + hash"]
  P --> R["FindUsing: selected target hash"]
  F --> O["EF Files → Archive filter → project Uses.Hash"]
  R --> I["EF Files where any Uses.Hash matches → project Files.Hash"]
  O --> M["All loaded Archives → keyed TransformMany → membership filter"]
  I --> M
  M --> V["New RedFileViewModel → Bind → RightItems"]
```

The selected row carries basename except where the archive supplies a relative
path override. Its source is the live archive enum and its hash is the archive
entry key. The generator stores the archive's name, so a nonempty display
override can disagree with a leaf name even for identical bytes. Query paths do
not normalize casing, separators or archive alias names. Database equality uses
default SQLite collation. The use of `RightSelectedItem` inside the scheduled work
and the later unconditional publication supply no installation or selection
generation check. [Row identity][row] · [WPF queries][wpf] · [Archive paths][archive-relative]

The first two statements are the exact shapes emitted by EF Core 9.0.2 in
the isolated Mac probe using the pinned entity/model and the same LINQ. Only
the connection path/mode, logging and captured parameter names differ from
WPF source. The outgoing LEFT JOIN preserves a matching source record with
an empty children collection. The ORDER BY serves EF's collection
materialization and does not sort final Asset Browser rows. Execution logs
show one DbCommand per direction for this fixture.

```sql
-- Find Uses, outgoing: EF Core 9.0.2
SELECT "f"."Id", "a"."Id", "r"."Hash", "r"."RedFileId"
FROM "Files" AS "f"
INNER JOIN "Archives" AS "a" ON "f"."ArchiveId" = "a"."Id"
LEFT JOIN "RedFileUse" AS "r" ON "f"."Id" = "r"."RedFileId"
WHERE "a"."Name" = @__archiveName_0 AND "a"."Source" = @__archiveSource_1
  AND "f"."Hash" = @__mesh_2
ORDER BY "f"."Id", "a"."Id", "r"."RedFileId";

-- Find Using, incoming: EF Core 9.0.2
SELECT "f"."Hash"
FROM "Files" AS "f"
WHERE EXISTS (
    SELECT 1 FROM "RedFileUse" AS "r"
    WHERE "f"."Id" = "r"."RedFileId" AND "r"."Hash" = @__target_0
);

-- Edge-first audit variant. Preserves owner identity and exposes the missing
-- target-leading index. This is a candidate query shape, outside pinned WPF.
SELECT a.Name, a.Source, f.Hash
FROM RedFileUse u JOIN Files f ON f.Id = u.RedFileId
JOIN Archives a ON a.Id = f.ArchiveId
WHERE u.Hash = :target;
```

On both commands the selected tab or configured search scope does not restrict
`_archiveManager.Archives.Connect()`. ProjectArchive is a separate property.
The codes use `TransformMany(x => x.Files.Values, y => y.Key)`, filter by hash
membership, instantiate row view models and dispose the subscription
immediately. Database duplicates can turn into repeated membership tests.
Live duplicates can lose identity during the keyed reactive pipeline. The
enumerable TransformMany emits children with the supplied key even if equal;
it does not provide an archive precedence comparer. The pipeline can map a historical base edge to an overriding mod with the same
hash. In an isolated recreation with the pinned DynamicData assembly, feeding
two archives in Base/override order retained the override row. Reversing the
enumeration retained Base for the same hash. This confirms order-sensitive
replacement in that pipeline. It cannot determine the winning archive in a
live WPF installation. [Keyed binding adaptor][dynamic-bind] Explicit
`ArchiveManager.GetGameFile` precedence and the textual search's filter then
`GroupBy().First()` are different paths. Treat the WPF collision winner and
row order as unconfirmed without a pinned WPF runtime fixture, especially
when multiple sources contain the result hash. [Queries][wpf] · [DynamicData 9.1.1][dynamic] · [Archive precedence][archive-precedence] · [Text search][wpf-search]

Unknown hashes can participate in SQL equality and be displayed if a live
archive contains a matching key. Targets missing from every loaded archive
disappear from the list. No explicit stable ordering after SQL, pagination, result
reuse, stop button, deadline or Partial state is defined. Find Using turns
progress off in its catch and suppresses collection notifications on publish.
Find Uses writes without that special suppression, logs and throws before
the normal progress reset on exception. Both raise the same generic database
error and offer plugin installation when the manifest says it is absent. The
WPF general exception handlers route errors to logging, and the log-code
helper maps 0x3002 to the Resources troubleshooting page. [App handlers][errors] · [Error mapping][error-code]
[Queries][wpf] · [Row display][row]

## 6. Coverage and provenance matrix

| Input | Evidence and consequence |
| --- | --- |
| Base and Phantom Liberty | Artifact contains both, for 77 PC-style archive identities. Existence of archive or file rows does not prove full edge coverage, because a missing dump and a no-edge file have identical DB representation. Generator consumes strings and recognized nested buffers. [Generator][generate] |
| Legacy `.archive` and REDmod | ArchiveManager loads both as Mod. Artifact has no Mod rows and the generator accepts Base/EP1 dumps. Selected mod Find Uses has no recorded outgoing row. Find Using can still return game parents for the mod's hash or map a returned parent hash onto a mod row. No new mod edges come from this path. The optional live header scan discards its returned import list. [Mod loading][archive-mod] · [Mod scan][mod-import-scan] · [Queries][wpf] |
| ArchiveXL and dynamic paths | No ArchiveXL runtime resolver joins the relation DB. Declared CR2W imports can be captured when present. Custom rules, aliases and runtime edges outside collected imports have no completeness contract. WScript validation is separate. [Dump][dump] · [Generator][generate] · [Scripts][scripts] |
| Unpacked project files and user-created resources | Absent as relationship sources and targets from standalone project metadata. A packed mod can participate only in live hash mapping unless read by another mechanism. Separate ProjectArchive resolution does not enter these commands. [Archive manager][archive-precedence] · [Queries][wpf] |
| Replaced game asset at same hash | Outgoing lookup gates on present archive name and Source, without fingerprint. A mod selected as Mod does not directly reuse Base outgoing data. The incoming/hash mapping path can conflate versions or origins. A patched file at the same name/source/hash can serve stale edges. [Context][model] · [Queries][wpf] |
| Unknown or absent hash | Integer lookup works for known DB rows without depot strings. 429,325 edges refer to absent target rows. The UI shows results only where current archive entries can be mapped. Hash-only unresolved edges can already have been dropped during generation. [Package imports][package-imports] · [Generator][generate] · [Queries][wpf] |
| Removed mods, changed list, or second installation | The current loaded archive set changes mapping. The app-data relationship data stays single and shared; plugin manifests live under each game's tools directory. There is no generation tie from plugin to the current archive bytes. Plugin
  init repopulates from the active game manifest at startup. The pinned
  callers inspected did not show a dedicated database rebind on path change. [Plugin paths][plugin-init] · [DB context][model] |
| Build mismatch and native macOS | The store carries no app Reader version, game build, executable hash, DLC manifest, per-archive fingerprint or coverage marker. Same leaf names and known pairs establish useful overlap only. Platform compatibility with the inspected macOS installation requires archive-specific coverage evidence. [Context][model] · [Generator][generate] |

## 7. Trust, platform and delivery constraints

```mermaid
flowchart LR
  N["External release or local DB: untrusted bytes"] --> V["Proposed isolated validation and import"]
  S["Approved provenance + expected digest + compatible build manifest"] --> V
  V --> P["Versioned app-owned relationship product: bounded rows + origin"]
  P --> C["A05 selects a source, filters and combines with live catalogue"]
  A["Current archive, exact identity"] --> W["Existing single-archive sandbox Worker"]
  W --> C
  C --> U["Paged results with provenance and coverage"]
  W --> D["Payload access and dependency fallback"]
```

Pinned package versions are explicit in `Directory.Packages.props`.
EF Sqlite and Microsoft.Data.Sqlite.Core 9.0.2 originate at EF Core commit
`7bb42e8dd6df45b8570b7cb7ccdcfd5fb6460b0e` per published NuGet metadata.
The EF metapackage declares SQLitePCLRaw bundle/core 2.1.10. The WolvenKit
projects that directly reference the native package select
`SQLitePCLRaw.lib.e_sqlite3 2.1.12-pre20260709125052` from the central props.
Its downloaded package lists native Windows x64, macOS ARM64, Linux ARM64
and Linux x64 among its RIDs, with additional variants. Package contents
prove availability of binaries. Project-specific resolved dependency graphs
and the native SQLite version shipped in every WPF artifact were not measured.
DynamicData 9.1.1 is pinned at `9420bf4a54335f1685f5eaf6814f3132938da114`.
Octokit 14.0.0 mediates release discovery. The utility pins
EFCore.BulkExtensions.Sqlite 8.1.2, whose nuspec identifies source
`f465385910727e01ed4088768756de94235af4df` and declares EF SQLite Core
8.0.11 and SpatiaLite dependencies. The checked utility uses bulk inserts.
There is no evidence that the published relation DB uses spatial features,
or that SpatiaLite is needed to consume it. Collected package metadata is
separate from evidence of the executable used to generate 2.3.0.
[Central versions][versions] · [EF package][ef-pack] · [Native RIDs][native-nupkg] · [DynamicData][dynamic] · [Octokit package][octokit] · [BulkExtensions package][bulk]

| Platform | What is established |
| --- | --- |
| macOS ARM64 | Isolated queries read the original artifact on this machine. The existing Worker read actual Steam resources separately. No transplanted EF runtime, acceptance of a new installer, or new Worker capability was tested. |
| Windows x64 | Pinned GUI is win-x64, with WPF/Windows game layout and bundled native package reference. Current Avalonia production Worker remains BLOCKED. No WPF or new Avalonia SQL runtime was tested here. |
| Linux ARM64/x64 | Native package RIDs exist. No runtime acceptance. Archive Worker and relationship-import capabilities require separate verification. |
| All | SQLite format portability cannot establish archive build compatibility or safe input handling. No change to 2 GiB process-tree cap, 16 MiB frames, single-file grants, authenticated ArchiveProjectionStore or source identity validation. |

Security review:

- The observed WPF LINQ contains no user-built SQL command text. Equality
  predicates use captured inputs. No SQL injection route was found in the
  two call graphs. This does not establish safe parsing of a malicious
  database, ZIP or KARK. Extension loading, schema objects, virtual tables,
  attachment, triggers and sidecars need an explicit policy if external
  SQLite is accepted. Selecting only known prepared statements is necessary
  but insufficient. [WPF queries][wpf] · [SQLite defensive configuration][sqlite-security]
- ZIP extraction checks file path prefixes but its directory-entry branch
  creates the computed directory before that check. It overwrites files and
  lacks an explicit link/reparse, archive resource budget and rollback
  policy. This is a source-confirmed edge in the installer and was not
  exercised against a real game path. `OodleTask` trusts the declared
  allocation size, materializes the input, output and extra copies, then
  writes directly. It captures the decoder return length without comparing
  it to the announced size in that method. [Extractor][plugin-extract] · [Codec][oodle]
- At audit time, the measured 90 MB KARK input and 437 MB raw DB exceeded
  the general Avalonia decoder limits. The isolated audit used a reference
  decoder on a verified release. The authorized completion now provides a
  builtin fixed-release guarded decoder with file-backed input/output and
  verified ZIP, KARK and raw DB digests. Ordinary game-payload limits remain
  unchanged. This closes the external-tool requirement for Resources 2.3.0.
  [Completion contract and measurements](relationship-snapshots.md#a05-completion-validation)
  · [Boundary][native-boundary] · [Audit decoder provenance][codec-audit]
- Use immutable read-only connections only for a verified stable file.
  SQLite's immutable mode skips locking and change detection. Donated or
  user-writable DB paths can be replaced, and stale WAL can change the
  logical snapshot. A future import must pin the actual file, reject
  unexpected sidecars or copy a consistent snapshot, verify file and schema
  allowlists, enforce file/page/row/work limits, block extension loading
  and cap output. Read-only connection arguments and locks are scoped to
  the persistence product. The 2.2.0 and 2.3.0 ZIPs contain only KARK and both
  decoded headers mark WAL format. 2.3.0 failed a normal provider
  Mode=ReadOnly query in the no-write sandbox with no sidecars. The same
  provider succeeded with the verified copy addressed as immutable. A
  normalized product should publish a portable, finalized single-file
  snapshot with an explicitly verified journal policy. Archive/catalog paths
  are never grants.
  [SQLite URI contract][sqlite-uri] · [SQLite defensive configuration][sqlite-security]

### Licensing and provenance

WolvenKit's repository root carries GPLv3. The Resources 2.3.0 tag and
inspected main tree did not supply an explicit data-artifact licence or a
licence entry in the release ZIP. Its README provides download/installation
instructions. Copyright and licensing for the software, individual scripts,
generated game-derived metadata and distributed DB are separate questions.
GitHub release availability and a matching digest establish what was
published. They do not grant permission to rebundle, mirror or generate a
derived redistributed dataset. CD PROJEKT RED publishes separate guidelines
for fan content. This audit found no permission specific to this database.

**Distribution record:** the owner authorized integration as part of the
WolvenKit port. The candidate acquires the official upstream release on
request. Bundling and mirroring remain separate release decisions. [WolvenKit GPL][gpl] · [Resources tree][resources-tree] · [Resources README][resources-readme] · [CDPR guidelines][cdpr]

## 8. Performance and live comparison

The fixed SQL measurements used Python's SQLite 3.50.4 against a read-only
immutable copy. First queries use newly opened connections with filesystem pages
already touched during artifact verification. Warm medians repeat on that
connection. Cold OS page cache, WPF archive enumeration/binding and compositor
presentation were **NOT MEASURED**.
This is SQL latency and row materialization only. The connection metric
includes setting `query_only`, `trusted_schema=OFF` and memory temp store.

| Read-only original 2.3.0 query | Rows | First query | Warm median | Warm CPU median |
| --- | ---: | ---: | ---: | ---: |
| Outgoing Herrera .mesh | 1 | 0.177 ms | 0.003 ms | 0.003 ms |
| Outgoing nonexistent Mod source | 0 | 0.065 ms | 0.002 ms | 0.002 ms |
| Incoming correlated, A05 fixture target | 3 | 522 ms | 523 ms | 522 ms |
| Incoming edge-first syntax, fixture target | 3 | 427 ms | 424 ms | 424 ms |
| Incoming with retained archive provenance, fixture target | 3 | 453 ms | 445 ms | 445 ms |
| Incoming correlated, most common observed target | 34,684 | 521 ms | 524 ms | 524 ms |
| Incoming correlated, missing target | 0 | 509 ms | 517 ms | 516 ms |

New connection and settings cost 0.109–0.325 ms in this sample. Outgoing
used three covering lookups. Both unmodified incoming forms can start with
a full scan of 1,756,564 Files rows. The correlated form seeks the owner
prefix and target in the edge PK for each owner. The provenance form scanned
the 77-archive table, enumerated files per archive, then sought owner/target
in the edge PK. These are observed plans and table cardinalities, rather
than engine-level visited-page counters. Row counts and select results include
three owners with one repeated file hash in the fixture. The instrumented
program's maximum RSS was 515 MB including expensive global cardinality and
grouping queries. The separate system SQLite integrity and FK checks used
about 12 MB peak RSS and 6.35 s. Peak isolated codec/extraction run was about
729 MB RSS, 718 MB physical footprint, 1.44 s wall for hash/read/decode/write,
including 0.69 s inside the audit decoder. Transfer and install time were
excluded. The WPF decompressor makes different copies.
[Measured artifact and commands](#appendix-source-evidence-and-reproduction)

The separate EF harness used the published osx-arm64 native binary (SQLite
3.53.3), EF Core 9.0.2 and the read-only URI. Context construction was 49.1 ms.
After `ToQueryString` had generated SQL, the first materialized outgoing and
incoming lists took 63.5 ms and 685.5 ms. Four further runs had medians 0.63 ms
and 437.9 ms respectively. One DbCommand returned one outgoing dependency and
three incoming owners. Peak harness RSS was 111.5 MB. This is provider and
materialization latency on macOS without the WPF UI.

Accepted Stage 3 baselines remain distinct. Stage 2's profiled Inspector
Find Using took 18.24 s and seven launches with Partial coverage. Stage 3
observed 18.09 s and five launches on the profiled GUI command. The separate
Stage 2 textual `used_by:` scenario took 9.87 s with 15 starts. Its
`ResolveCoreAsync` traverses archives when passed no scope from the
single-archive textual entry point, then applies the output archive filter.
The counters include Worker setup, reads and mapping. A05 limits reverse
work to eight archive attempts or 16 s between starts, has a 4 s internal
per-archive scan budget, and applies the outer 30 s search deadline.
The exact work inside remaining calls can extend past the 16 s checkpoint.
These baselines do not make a DB query an end-to-end replacement.
[Stage 3 baseline and candidate][stage3] · [A05 budgets][a05] · [Worker scan][aval-reader]

### Live imports and isolated reverse-index comparison

The accepted Stage 3 sandbox Worker read six selected resources from the native
Steam installation. The relationship comparison joined the published DB by
archive leaf name, Base/EP1 source and uint64 hash, and compared outgoing hash
sets before GUI mapping. The archived A05 positive fixture
`3297851158410536662 → 17346902777860759867` exists in the released database
under both `basegame_2_mainmenu.archive` and `ep1_2_gamedata.archive`.
The DB reverse query returns three origins for the target, including that
source hash twice. Four live results marked complete matched SQL sets, and
the two live fixture reads marked Partial both found the expected edge.
Agreement on these six samples establishes overlap, with no completeness
claim for either source. [A05 integration fixture][aval-fixture]

| Archive and source key | Worker outgoing hashes | SQL outgoing hashes | Overlap |
| --- | ---: | ---: | ---: |
| Base appearance `2671184550619933470`, Herrera .mesh | 1 | 1 | 1 |
| Base mainmenu `3297851158410536662` | 1, Partial | 1 | 1 |
| EP1 gamedata `3297851158410536662` | 1, Partial | 1 | 1 |
| Base appearance `13867344139419214728` | 14 | 14 | 14 |
| Base appearance `3536239982910590909` | 0 | 0 | 0 |
| Base animation `11949029283864263975` | 0 | 0 | 0 |

A single scratch-only reverse index `(Hash,RedFileId)` on a fork of 2.3.0
changed the provenance query to a covering target seek and two PK joins.
The file grew from 437,616,640 to 623,943,680 bytes. Building the index
took 5.41 s with about 100 MB peak RSS on this Mac. A three-origin
query measured 2.84 ms on first use and 0.005 ms warm, at 0.005 ms CPU
median. A 34,684-origin query took 44.68 ms first and 36.64 ms warm,
at 36.61 ms CPU median. An absent target took 1.41 ms first and 0.002 ms
warm. These are local fork measurements. The public DB does not ship
the index, and serving the same number of GUI rows remains separate work.

## 9. Version and provenance matrix

| Component or revision | Verified difference | Compatibility implication |
| --- | --- | --- |
| WolvenKit main `c6065b22f70cb0a53913f5440d112ab1b7dd00a4` | Pinned behavioral baseline | No app handshake pins Resources or checks game version. |
| WolvenKit dev `d716dcecf2624b7171b39d579e4aa94ce1483d5a` | GitHub compare reports 897 commits ahead, none behind. Context, AssetBrowserViewModel, PluginService and RedDatabase files compare equal after line-ending normalization. | This targeted source comparison found no different lifecycle, model or SQL in those files. Other branches, tags and unexamined transitive changes retain UNKNOWN status. [GitHub compare][later] |
| Resources 2.2.0 `77d6abf47d74afeb8438544e7d995a3e685cef49` | 464,211,968 raw bytes, 77 archives, 1,754,633 files, 8,773,577 edges. Same three domain tables/keys, schema cookie 5, user_version 0, no `sqlite_stat1/4` in inspected DDL. KARK Git blob `022235f708d2ea5f66f872321d1890c69c60b843` matches the release ZIP entry. | Shows data and SQLite housekeeping changed between artifacts, even though current relationship queries can use the same domain schema. No game-build claim. [2.2.0 release][release22] |
| Resources 2.3.0 `3d6308d0d887eabbebcf44227dae9a81310c0363` | Compared with 2.2.0, +1,931 file rows, +28,992 edges, same source archive counts. `sqlite_stat1/4` added. Published KARK equals Git blob `d564772b49cc53a2d117337aa99a4da865b7e81e`. | Same query schema does not mean equal answers. File version can be accepted only against a provenance and coverage policy. [2.3.0 release][release] |
| Older Resources tags and current main | Binary commits and release metadata inspected. Legacy ZIP naming precedes 2.x; main also changes scripts/templates. | Older schema and exact game builds UNKNOWN beyond the measured releases. A version tag resembling a Cyberpunk patch is weak evidence without a manifest. [Tags][releases] · [History][kark-history] |

## 10. Avalonia parity and impact

| Capability | Pinned WPF | Current Avalonia | Port decision for review |
| --- | --- | --- | --- |
| Relationship authority | Static published SQLite snapshot for Base/EP1 | Live exact archive payload, bounded imports/index | Keep live path for missing, unvalidated, modified, custom or uncovered sources. Treat snapshot rows as facts about their verified source version and declared coverage. |
| Find Uses | Outgoing selected archive+source+hash; global result hash mapping | `DependencyDirection.UsedBy` reads outgoing on selected document key; candidate filtering in actual scope | Same semantic direction. Reuse exact source ownership and the approved candidate scope. |
| Find Using | Incoming target hash; projects parents as hashes, discarding SQL owner | `DependencyDirection.Using` scans per-archive origins before mapping and returns Partial where required | Same direction. Preserve origin before candidate selection and precedence. Do not claim a replaced file uses a target because the original game row did. |
| Textual operators | Dormant in pinned parser/predicate pair | Working `using:` (incoming) and `used_by:` (outgoing), composed by intersection. Single-archive outgoing textual source resolution defect. | Preserve existing useful extension. Correct the source operand scope under a separately reviewed test. Keep text and Inspector parity cases separate. |
| Mods / REDmod | Can appear in live result mapping; no persisted edges | Can be parsed through current Worker within budgets. No game-build DB dependency. | Preserve live coverage and existing limits for mods and overrides. Mark dynamic dependencies outside observed data. |
| Unknown hash / collisions | Hash join only, with collision side effects from keyed mapping; SQL no paths | ResourceKey carries archive ID and ulong. Current CatalogIndex maps names and applies stage-approved scope/precedence. | Bind uint64 intentionally, retain archive identity, preserve numeric fallback, separate hash equivalence from origin/provenance. |
| Reuse | Installed static DB, short-lived context per command. No app-level query cache | Eight in-memory per-archive indexes keyed by archive stamp; Stage 1 catalogue contains no relation data | Add relationship provider only behind the current A05 query seam, avoid a second resource catalogue. Any derived cache needs independent key/version/authentication. |
| Security / delivery | Generic plugin ZIP, in-place DB, no verified publisher digest or build metadata | Worker isolates payload with single grant and source validation. Authenticated catalogue cache only for metadata. | No Desktop import of arbitrary SQLite. Future data can accelerate discovery only. Open/Inspect/A08 must still verify live resource and grant. |
| UI and phases | Replaces Asset Browser RightItems; no Partial | Inspector and text route already provide explicit coverage, pagination and cancellation | Keep state/version checks from Stage 3. A07 workspace has no data dependency. A08 must not derive write/extract authority from matches. |

[A05 app flow][a05] · [Avalonia direction binding][aval-ui] · [Worker imports and edges][aval-reader] · [Archive version / Candidate resolution][aval-workspace]

## 11. Adversarial review

The real DB, its two versions, the six Worker samples and isolated SQL fixtures
were used to challenge the inferred conclusions. The table distinguishes WPF
code behavior from experiments. Full live WPF fault injection was unavailable.

| Scenario | Pinned evidence and observed check | Avalonia guarantee to preserve or seek |
| --- | --- | --- |
| Missing plugin or DB | Manifest version alone gates. Absent manifest opens install prompt, while present manifest plus missing DB reaches a query error. Isolated read-only SQLite returned unable-to-open. [Gate][plugin-gate] · [Commands][wpf] | Keep working A05 Worker or show explicit unavailable, never zero-as-complete. |
| Old DB, new game, Reader mismatch | No build/schema handshake. 2.2 and 2.3 have equal domain schema and different counts. No exact game mismatch run in WPF. [Model][model] · [Update][plugin-kark] | Require build and origin evidence or downgrade and fall back. Keep Reader semantics versioned. |
| Missing edges or optional declarations | No incomplete marker. Generation drops numeric-only unresolved imports and can reuse stale dumps. Actual 429,325 unresolved targets; two selected live reads Partial. [Generator][generate] | Surface coverage independently from existence of result rows. |
| Mod installed, replaced, removed, or archive order changed | No source edge is added. Mapping changes against the live cache. An isolated fixture with two same-hash parents returned both candidates after dropping origin, although only base used the target. [Archive loader][archive-mod] · [Queries][wpf] | Keep source-specific matches and verify current precedence before mutation or payload access. |
| Unknown hash or multiple archives | DB has no paths. Real 39,058 repeated hashes, including the known fixture in two archives. SQL sign conversion preserved both. [Model][model] | Show numeric fallback and retain source keys. Explicit All Sources must remain distinct. |
| Direction swapped | Actual query for fixture target returned three parents. Exact outgoing query from each known origin returned the expected target. [Queries][wpf] | Directed assertions for UI commands and textual operators. |
| Stale cached answer and second installation | Shared app-data DB, per-game manifest and stored compressed hash. Source can switch without invalidating the DB or older answer set. App init has one plugin-init caller in the pinned scope. [Startup][startup] · [Manifest][plugin-init] · [Settings][settings] | Bind results to installation generation, scope and per-archive version, and index/product identity. |
| Interrupted update, corruption, wrong schema, read-only or locked directory | Nontransactional extraction and DB publication, generic SQL exception. Isolated truncated DB returned malformed, valid wrong-schema DB failed the table query. Locking and permissions were not tested in a WPF process. [Install][plugin-kark] · [Extract][plugin-extract] | Retain previous verified product and only publish a fully confirmed stage. Optional acceleration failure leaves A05 available. |
| No network | Confirmed installed SQL path performs no network call. Latest release request precedes reuse of cached ZIP. Live outage drill NOT TESTED. [Installer][plugin-install] · [Query][wpf] | Offline startup and existing query capability remain independent of optional update. |
| DB spoof or replaced inode | No trusted expected DB digest, inode or archive version checks in context. ZIP SHA-256 and tag blob verified in the audit. Inspection did not attempt hostile SQLite exploitation. [Context][model] · [KARK comparison][plugin-kark] | Reject untrusted input outside isolated validation, and keep cache from authorizing payload access. |

## 12. Architecture alternatives and proposed checkpoints

| Approach | Benefit | Cost and blocker |
| --- | --- | --- |
| Install and read upstream DB in Desktop | Minimal conceptual change from WPF, quick outgoing lookup | Unsafe trust expansion for arbitrary native SQLite. Missing archive provenance, stale/Partial ambiguity, 437 MB raw storage and slow unindexed reverse scan. Codec guard and distribution rights gate remain. Reject as a default design. |
| Validated snapshot accelerator inside current A05 | Indexed Base/EP1 candidates with archive origin, stable UI, fast and conservative fallback | Needs provenance and delivery approval, schema and platform validation and sufficient archive version evidence. A coverage decision must distinguish exact and partial sources. Additional storage, update and validation CPU must be measured. |
| Improve the existing live path first | Reads installed data and covers mods, overrides and new resources without distribution assumptions. Keeps current grant. | Requires targeted A05 scope fix, exact-hash resolution and reviewed versioned live index reuse. Cold work can still exceed current interactive budgets, with Partial results. |
| Generate local data with a derivative of the upstream utility | Reproducible lineage can be attached to a known install and Reader | Current utility has Windows assumptions, disk/CPU cost, unresolved numeric imports and stale-dump risks. A port would be separate research. It cannot be treated as a cheap fallback during an interactive command. |

Recommend **a provider seam inside A05 with live Worker fallback**, followed by
a reviewed static accelerator only when delivery and coverage gates close.
Keep the selected live archive key through lookup, joins and mapping. A
relationship result is a discovery hint for an unverified source and must
carry its limitations. An exact negative answer requires complete coverage
for the requested scope. Do not promote a database/catalog match to a grant.

Proposed gates for later approval:

1. Confirm release provenance, rights and coverage policy. Agree on a common
   lineage manifest with exact game build, platform/layout, archive identity,
   generator/Reader version, schema version, sizes/digests and omissions.
2. Fix and cover single-archive operand scope and bound exact-hash source
   resolution within current A05. Measure separately from static acceleration.
3. If the provenance gate passes, evaluate one isolated import and bounded
   query route with preverified content. Compare a target-leading index or
   normalized compact representation. Preserve old product on failed update.
4. Connect the accepted provider to existing A05 scopes, paging and results.
   Exercise game data, mod fallback and source changes. Keep A03 and Stage 3
   behavior. No persistent format or additional platform grant before review.
5. Compare paired end-to-end runs and measure scan/update CPU and disk cost,
   not just SQL. Keep Windows/Linux NOT TESTED until dedicated platform runs.

### Future acceptance and negative tests

- Outgoing and incoming exact sets and origin keys on directed Base, EP1 and
  mod fixtures. Compare against pinned commands and live imports with reported
  coverage. Check overrides, duplicate names, unknown hashes, self-edges,
  identical hash across unlike origins, and stale or uninstalled mods.
- Known data and a high-cardinality target. Capture query-plan work,
  page count, first-row and complete-result latency, CPU, RSS, IPC,
  cache hits and launches. Compare paired variants on the same game and
  validated scope. Test cancellation during import, query, and publication.
- Missing/offline, wrong schema, old version, malicious object names/triggers,
  oversized fields, signed values, traversal ZIP members, malicious KARK
  lengths, inconsistent or stale WAL, DB replacement, interrupted update,
  denied permissions and exhausted disk. Keep last verified product when safe.
- Change active installation, mod order or archive identity while a query is
  in flight. Maintain selection and A03 snapshots. Never grant access from a
  cached path. Unknown or uncovered scope returns accurate Partial/NoData and
  keeps existing Worker fallback.
- macOS ARM64, Windows x64 and Linux ARM64/x64 each require native runtime
  tests. Windows production Worker remains BLOCKED until its independent
  policy and runtime acceptance gates pass. Keep current caps and one-file
  archive grants throughout. [Worker platforms][platforms]

## 13. Open questions and blockers

| Question | Evidence required |
| --- | --- |
| OPEN for redistribution | The authorized acquisition path uses the original public release. Bundling or mirroring is a separate release decision. |
| BLOCKED for authoritative static coverage | Release-run manifest with actual PC input game/store/patch, DLC and languages, generator and Reader commits, archive version fingerprints, failed/omitted resources, environment and codec provenance. Code and a matching release artifact do not identify the release execution. |
| IMPLEMENTED in completion iteration | A Resources-specific guarded native entry accepts the pinned released sizes using file mappings. General resource limits remain unchanged. See relationship-snapshots.md for validation. |
| UNKNOWN | Whether other release generations kept or discarded unresolved hashed imports exactly as current utility code. Exact build/locale provenance and edge accuracy outside the measured fixtures. |
| UNKNOWN | WPF end-to-end timing, definitive GUI collision winner on real mixed mod/base loads, locking/permission tests in WPF, actual platform behavior on Linux/Windows after a future port. |
| UNKNOWN | Semantics of possible out-of-repository release scripts or unpublished maintainer procedures. Comparisons cover inspected main/dev files and listed released data only. |
| UNKNOWN | Which vetted SQLite or derived data product gives the best total cost once validation, disk footprint, high-cardinality joins and GUI mapping are included. |

## Appendix. Source evidence and reproduction

All WolvenKit source links below pin the specified SHA. External package and
release links pin the version or public commit wherever the publisher exposed
one. WPF binaries and the public data release have independent version clocks.

| Evidence chain | Pinned locations |
| --- | --- |
| Generator and utility host | [DumpStrings][dump], [database Stage A–C][generate], [configuration and DI][setup], [MSTest utility dependencies][utility-project] |
| Reader, hash and collection | [CR2W file tables][cr2w], [buffer collector][buffers], [nested package hash handling][package-imports], [collection and cleanup][collection], [ResourcePath][resource-path], [Oodle task][oodle] |
| EF behavior and discovery | [model/connection][model], [three entity files][entity], [versions][versions], [packaging][projects], [EF Core source][ef-repo], [native NuGet][native-nupkg] |
| WPF ingress/egress | [context menu][xaml], [binding/selection][binding], [commands][wpf], [row identity][row], [parser][wpf-parser], [predicate mapping][wpf-predicate], [text scope][wpf-search], [error handling][errors] |
| Dynamic mapping and archive registration | [DynamicData TransformMany][dynamic], [binding adaptor][dynamic-bind], [archive cache][archive-cache], [game paths][archive-base], [mod loader][archive-mod], [mod scan entry][mod-scan], [name overrides][archive-relative], [normal precedence][archive-precedence] |
| Plugin owner and settings | [DI][di], [startup][startup], [game root/config][settings], [Plugin ID][plugin-id], [manifest][plugin-init], [download/install][plugin-install], [SHA-512/decode][plugin-kark], [extract][plugin-extract], [uninstall/serialize][plugin-remove], [latest URL][plugin-url], [plugin row actions][plugin-row], [Sync][plugin-page] |
| Repository and production packaging | [WPF publish workflow][app-build], [unit test workflow][test-ci], [Resources tag tree][resources-tree], [packaging CI][release-ci], [Pages][pages-ci], [public releases][releases], [asset metadata][release-api], [manual usage][resources-readme], [commit trail][kark-history] |
| Separate consumers | [Download scripts][scripts], [templates][templates], [TweakDB][tweaks], [hash service][hashes], [Witcher cook][witcher] |
| Avalonia and audit fixtures | [A05 mapping and budgets][a05], [UI directions][aval-ui], [live Reader][aval-reader], [source lookup][aval-workspace], [positive fixture][aval-fixture], [Stage 3 profile][stage3], [codec boundary][native-boundary], [platform status][platforms] |

### Reproducible scope

1. Put the original public ZIP in a private scratch directory. Compare
   SHA-256 to the release asset metadata for 2.3.0. For historical 2.2.0,
   the API supplies no digest. Compare the extracted KARK's Git blob hash
   with its tag tree, and check the ZIP CRC. For the second comparison the
   observed ZIP SHA-256 was
   `a45498c37b9b2dbaa7ad5b66b5dd8c9a87d28724ce21bc71723283f8565e6a1b`.
   Restrict extraction to the one expected entry, rather than applying the
   upstream installer in a game or profile.
2. Decode only verified KARK in an isolated process, checking marker,
   uint32 length, output limit and exact produced length. This research
   used the existing ARM64 reference decoder with network denied and writes
   limited to scratch. Verify the SQLite signature and hashes and open
   the copied DB with a file URI using `mode=ro&immutable=1`.
3. Reproduce physical schema and metrics with SQLite shell or Python:
   `.schema`, `PRAGMA schema_version`, `PRAGMA user_version`,
   `PRAGMA integrity_check`, `PRAGMA foreign_key_check`, count per Source,
   and `EXPLAIN QUERY PLAN` for the bound queries in section 5. To reproduce
   absent targets, join each edge to a distinct set of Files.Hash and
   count unmatched rows, avoiding a repeated unconstrained Files scan.
4. Measure the original schema first. On a **separate writable scratch
   copy** create `CREATE INDEX audit_reverse ON RedFileUse(Hash,RedFileId)`.
   Repeat the provenance query for a three-row target, a missing hash and
   a popular hash. It is normal for the write step to use the copied
   database's journal. Do not reuse that copy as the release artifact.
5. Compare six fixture selects to `WorkerClient.ReadDependenciesAsync`
   with the accepted Mac package and the existing one-archive grant.
   Verify sets, origin and Partial before comparing latency. The EF
   query trace used already cached EF assemblies and the published
   osx-arm64 native binary through scratch references. It reproduced
   the two pinned LINQ statements without touching the repo, NuGet
   dependencies in the repo, AppData or the installed game.

[generate]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/Tests/WolvenKit.Utility/RedDatabase.cs#L20-L168
[setup]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/Tests/WolvenKit.Utility/GameUnitTest.cs#L27-L138
[dump]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/Tests/WolvenKit.Utility/DumpInfo.cs#L470-L560
[utility-project]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/Tests/WolvenKit.Utility/WolvenKit.Utility.csproj#L15-L45
[model]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Common/Model/Database/RedDBContext.cs#L7-L79
[entity]: https://github.com/WolvenKit/WolvenKit/tree/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Common/Model/Database
[di]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit/GenericHost.cs#L65-L109
[startup]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/Shell/AppViewModel.cs#L300-L344
[plugin-id]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Services/IPluginService.cs#L48-L84
[plugin-row]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/HomePage/Pages/PluginViewModel.cs#L113-L154
[plugin-page]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/HomePage/Pages/PluginsToolViewModel.cs#L21-L32
[plugin-init]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Services/PluginService.cs#L47-L166
[plugin-gate]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Services/PluginService.cs#L227-L231
[plugin-install]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Services/PluginService.cs#L233-L359
[plugin-kark]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Services/PluginService.cs#L362-L406
[plugin-extract]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Services/PluginService.cs#L408-L475
[plugin-remove]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Services/PluginService.cs#L477-L557
[plugin-url]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Services/PluginService.cs#L559-L576
[settings]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Services/SettingsManager.cs#L425-L445
[errors]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit/App.xaml.cs#L279-L356
[error-code]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit/Helpers/LogCodeHelper.cs#L30-L35
[cr2w]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.RED4/Archive/IO/CR2WReader.File.cs#L37-L102
[buffers]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.RED4/Archive/IO/CR2WReader.File.cs#L289-L335
[package-imports]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.RED4/Archive/IO/RedPackageReader.File.cs#L166-L205
[collection]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.RED4/Types/DataCollection.cs#L5-L46
[resource-path]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.RED4/Types/Primitives/Simples/ResourcePath.cs#L112-L205
[oodle]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Core/Compression/Oodle.cs#L551-L599
[wpf]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/Tools/AssetBrowserViewModel.cs#L275-L431
[wpf-parser]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/Tools/AssetBrowserViewModel.cs#L867-L978
[wpf-predicate]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/Tools/AssetBrowserViewModel.cs#L996-L1065
[wpf-search]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/Tools/AssetBrowserViewModel.cs#L1100-L1125
[xaml]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit/Views/Tools/AssetBrowserView.xaml#L464-L488
[binding]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit/Views/Tools/AssetBrowserView.xaml.cs#L71-L90
[row]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/Tools/RedFileViewModel.cs#L20-L52
[versions]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/Directory.Packages.props#L14-L104
[projects]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit/WolvenKit.csproj#L8-L77
[app-build]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/.github/workflows/release.yml#L112-L135
[test-ci]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/.github/workflows/unit-tests-on-pr.yml#L25-L38
[tweaks]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/Shell/AppViewModel.cs#L2367-L2388
[hashes]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Common/Services/HashService.cs#L20-L146
[witcher]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Controllers/Tw3Controller.cs#L1099-L1125
[scripts]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/ViewModels/Shell/AppViewModel.cs#L614-L696
[templates]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Helpers/RedTypeTemplateServiceHelper.cs#L39-L124
[archive-cache]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Modkit/Managers/ArchiveManager.cs#L48-L59
[archive-base]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Modkit/Managers/ArchiveManager.cs#L125-L194
[archive-mod]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Modkit/Managers/ArchiveManager.cs#L306-L457
[mod-scan]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/Helpers/ProjectResourceTools.cs#L1094-L1139
[archive-relative]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Modkit/Managers/ArchiveManager.cs#L495-L509
[archive-precedence]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Modkit/Managers/ArchiveManager.cs#L640-L716
[gpl]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/LICENSE#L1-L15
[release-ci]: https://github.com/WolvenKit/Wolvenkit-Resources/blob/3d6308d0d887eabbebcf44227dae9a81310c0363/.github/workflows/ci.yml#L6-L31
[pages-ci]: https://github.com/WolvenKit/Wolvenkit-Resources/blob/84c59b46b7366826cd5c8a05eb48764368246fde/.github/workflows/pages.yml#L30-L60
[releases]: https://github.com/WolvenKit/Wolvenkit-Resources/releases
[release]: https://github.com/WolvenKit/Wolvenkit-Resources/releases/tag/2.3.0
[release22]: https://github.com/WolvenKit/Wolvenkit-Resources/releases/tag/2.2.0
[release-api]: https://api.github.com/repos/WolvenKit/Wolvenkit-Resources/releases/assets/274652257
[resources-tree]: https://github.com/WolvenKit/Wolvenkit-Resources/tree/3d6308d0d887eabbebcf44227dae9a81310c0363
[resources-readme]: https://github.com/WolvenKit/Wolvenkit-Resources/blob/84c59b46b7366826cd5c8a05eb48764368246fde/README.md
[kark-history]: https://api.github.com/repos/WolvenKit/Wolvenkit-Resources/commits?path=red.kark
[dynamic]: https://github.com/reactivemarbles/DynamicData/blob/9420bf4a54335f1685f5eaf6814f3132938da114/src/DynamicData/Cache/Internal/TransformMany.cs#L81-L89
[dynamic-bind]: https://github.com/reactivemarbles/DynamicData/blob/9420bf4a54335f1685f5eaf6814f3132938da114/src/DynamicData/Binding/ObservableCollectionAdaptor.cs#L110-L132
[ef-pack]: https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Sqlite/9.0.2#dependencies-body-tab
[ef-repo]: https://github.com/dotnet/efcore/tree/7bb42e8dd6df45b8570b7cb7ccdcfd5fb6460b0e
[native-nupkg]: https://www.nuget.org/packages/SQLitePCLRaw.lib.e_sqlite3/2.1.12-pre20260709125052
[octokit]: https://www.nuget.org/packages/Octokit/14.0.0
[bulk]: https://github.com/borisdj/EFCore.BulkExtensions/tree/f465385910727e01ed4088768756de94235af4df
[sqlite-flags]: https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/connection-strings#mode
[sqlite-uri]: https://sqlite.org/uri.html#recognized_query_parameters
[sqlite-security]: https://sqlite.org/security.html
[cdpr]: https://www.cdprojektred.com/en/fan-content
[later]: https://github.com/WolvenKit/WolvenKit/compare/c6065b22f70cb0a53913f5440d112ab1b7dd00a4...d716dcecf2624b7171b39d579e4aa94ce1483d5a
[a05]: ../../src/WolvenKit.Application/ArchiveWorkspace.Dependencies.cs#L9
[aval-reader]: ../../src/WolvenKit.Adapters/ArchiveSession.cs#L255
[aval-ui]: ../../src/WolvenKit.Desktop/MainWindow.axaml.cs#L301
[aval-fixture]: ../../tests/WolvenKit.Tests/WorkerIntegrationTests.cs#L129
[aval-workspace]: ../../src/WolvenKit.Application/ArchiveWorkspace.cs#L196
[native-boundary]: ../../native/boundary.cpp#L23
[codec-audit]: ../../../KRAKEN_ARM64_VALIDATION.md
[stage3]: worker-architecture-history.md#stage-3-validation-record
[platforms]: ../building/worker-architecture-history.md#worker-scheduling-stage-3

[common-project]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Common/WolvenKit.Common.csproj#L86-L96
[app-project]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.App/WolvenKit.App.csproj#L67-L80
[cli-project]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.CLI/WolvenKit.CLI.csproj#L44-L49
[modkit-project]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Modkit/WolvenKit.Modkit.csproj#L37-L48
[functional-project]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/Tests/WolvenKit.FunctionalTests/WolvenKit.FunctionalTests.csproj#L22-L29
[unit-project]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/Tests/WolvenKit.UnitTests/WolvenKit.UnitTests.csproj#L98-L106
[actions-run]: https://api.github.com/repos/WolvenKit/Wolvenkit-Resources/actions/runs?head_sha=3d6308d0d887eabbebcf44227dae9a81310c0363

[mod-import-scan]: https://github.com/WolvenKit/WolvenKit/blob/c6065b22f70cb0a53913f5440d112ab1b7dd00a4/WolvenKit.Modkit/Managers/ArchiveManager.cs#L250-L300
