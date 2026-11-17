# Worker builds and validation

Run the commands from the WolvenKit Avalonia project root. Build outputs are under `artifacts/phase2.5/`. Each command requires a fresh run ID and writes local logs under `evidence/local-runs/phase2.5/execution/`. Keep these logs and game data outside Git.

## Asset Browser disk cache (Stage 1)

| Platform | Disk-cache runtime | Worker scope |
| --- | --- | --- |
| macOS ARM64, local APFS | **ACCEPTED** for the five physical owner GUI scenarios on the native Steam installation. | Existing one-archive grant. The owner confirmed mesh and rig opening through the Worker after restore. |
| Windows | **NOT TESTED**, disabled. | Production Worker **BLOCKED** and fail-closed. Diagnostic Worker results retain their separate scope. |
| Linux | **NOT TESTED**, disabled. | Earlier headless Worker validation retains its separate scope. |

See the [acceptance history and cache limits](../architecture/archive-projections.md#stage-1-acceptance-history).

## A05 relationship data

| Platform | Status |
| --- | --- |
| macOS ARM64/APFS | Builtin verified Resources ZIP/KARK preparation and persistent, incremental live relationship snapshots implemented and exercised on the real Steam installation, with 69/69 local origins processed and explicit incomplete coverage. Final GUI command profiling passed. Owner GUI acceptance pending. |
| Windows x64 | Portable SQLite layer, authenticated snapshot storage not enabled, runtime **NOT TESTED**. Production Worker **BLOCKED**. |
| Linux ARM64/x64 | Portable SQLite layer, authenticated snapshot storage not enabled, runtime **NOT TESTED**. |

[Relationship data, coverage and completion validation](../architecture/relationship-snapshots.md#a05-completion-validation)

## Worker scheduling (Stage 3)

| Platform | Stage 3 scope |
| --- | --- |
| macOS ARM64/APFS | **ACCEPTED** for Checkpoints 1–3 and all five physical owner GUI scenarios. |
| Windows | **NOT TESTED**, production Worker **BLOCKED**, disk cache disabled. |
| Linux | **NOT TESTED**, disk cache disabled. |

Stage 3 retains one active Worker grant and the pause while Inspector documents
are open. [Scheduling contract and validation](../architecture/worker-scheduling.md#stage-3-scheduling-contract)

## Worker dictionary preparation (Stage 2)

| Platform | Stage 2 scope |
| --- | --- |
| macOS ARM64, local APFS | **ACCEPTED** in the verified scope. Five physical owner GUI scenarios passed. |
| Windows | **NOT TESTED** for Stage 2. Production Worker remains **BLOCKED** and disk cache remains disabled. |
| Linux | **NOT TESTED** for Stage 2. Disk cache remains disabled. |

Stages 1 and 2 use the existing single-archive grant. Stage 2 uses embedded data on all
platforms. See the [dictionary lifecycle, results and limits](../architecture/hash-service-performance.md#stage-2-implementation-and-validation).

## macOS ARM64

Set up the toolchain and pinned checkouts described in [Building on macOS ARM64](macos-arm64.md).

```sh
python3 scripts/phase2_5.py build --platform osx-arm64 --run-id mac-build-01
python3 scripts/phase2_5.py test --platform osx-arm64 --run-id mac-tests-01
python3 scripts/phase2_5.py verify --platform osx-arm64 --run-id mac-verify-01
open artifacts/phase2.5/osx-arm64/WolvenKit.app
```

The test lane needs the approved game archives and corpus manifest. The integrity lane also checks the local Foundation preservation inputs. The abrupt host-exit result is recorded separately from the graceful cleanup and regression results.

## Ubuntu 26.04 ARM64

The verified target is a headless worker on Ubuntu 26.04 ARM64. Run as an unprivileged user. Install the ARM64 .NET SDK selected by [global.json](../../global.json), Python 3.11+, Git, a C++ compiler, CMake, Ninja and the Ubuntu Bubblewrap package. Provide the sibling WolvenKit and Kraken/SIMDe checkouts at the pins in [Dependencies](../dependencies.md). NuGet restore needs access to the pinned managed packages through a feed or local cache. The Bubblewrap profile expects the Ubuntu ARM64 loader and specific glibc, OpenSSL 3, zlib and ICU 78 runtime libraries. Keep the runtime and worker in separate trusted directories.

```sh
python3 scripts/phase2_5.py build --platform linux-arm64 --run-id linux-build-01
python3 scripts/phase2_5.py test --platform linux-arm64 --lane isolation --run-id linux-isolation-01
python3 scripts/phase2_5.py verify --platform linux-arm64 --run-id linux-verify-01
```

The isolation lane uses synthetic inputs. The host must have reachable local IPv4 and IPv6 addresses for the network positive controls. If Bubblewrap or the required namespaces are unavailable, keep the failure and diagnose the host policy. The launcher has no unrestricted fallback.

For real-input testing, supply authorized read-only archive copies at `content/basegame_2_mainmenu.archive` and `ep1/lang_en_text.archive` below the absolute input directory. Supply the matching `segments.tsv` at `../evidence/kraken-arm64/segments.tsv`. The manifest and the archives are local test inputs.

```sh
python3 scripts/phase2_5.py test --platform linux-arm64 --lane corpus --game-root /absolute/approved/inputs --run-id linux-corpus-01
```

This lane checks the native corpus under ASan/LSan and reads real archives through the production worker launcher and original Core/RED4. It does not launch the Linux desktop.

## Windows x64

From a macOS ARM64 development host, first build the macOS output to produce the pinned Core/RED4 assemblies. With the .NET win-x64 apphost package available from NuGet or a local feed, run the managed cross-build.

```sh
python3 scripts/phase2_5.py build --platform win-x64 --lane harness --run-id win-build-01
python3 scripts/phase2_5.py verify --platform win-x64 --run-id win-verify-01
```

The build verifies the harness apphost is PE x64. On a Windows x64 host with a compatible .NET 10 runtime, copy the full `harness` output directory and run these commands in PowerShell from that directory.

```powershell
.\WolvenKit.WindowsSandboxHarness.exe diagnose
.\WolvenKit.WindowsSandboxHarness.exe assert-fail-closed
.\WolvenKit.WindowsSandboxHarness.exe full
```

`assert-fail-closed` expects rejection without process launch. `full` exits 2 because production Windows archive access remains unavailable. **W3 Diagnostic Prototype — COMPLETED.** A separate Standard AppContainer diagnostic package passed the prototype acceptance criteria on physical Windows 10 x64 build 19045.6456 in UNC and local runs. Production security acceptance remains blocked. See [Windows sandbox scope and production requirements](../architecture/overview.md#windows-x64).
