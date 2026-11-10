# Build and run on macOS ARM64

This guide is for developers who want to build **WolvenKit Avalonia from source** on an Apple Silicon Mac. It covers the required sibling source checkouts, SDK/toolchain, package restore, local build/run, validation and common setup failures.

The current macOS ARM64 application is experimental. **Linux and Windows instructions are intentionally not presented as verified build/run procedures.** See the [Roadmap](../roadmap.md) for their actual status.

## What this guide does and does not require

An ordinary build should require only the documented source/toolchain/package inputs. You **do not** need an installed copy of Cyberpunk 2077 to build the workbench or open an empty window.

To browse game resources you need local `.archive` files. To execute the **full regression suite** you need specific authorized game archives and the native decoder corpus manifest described in [Development workflow](../development/workflow.md).

The produced developer bundle is unsigned and **framework-dependent**. It does not install a .NET runtime on another machine and is not a signed end-user distribution.

## 1. Check the platform and toolchain

### Reference environment

| Requirement | Expected state |
| --- | --- |
| Hardware | Apple Silicon (ARM64 / `arm64`) |
| macOS | Current developer bundle declares **macOS 27.0** as its minimum |
| .NET | ARM64 .NET 10 SDK selected by [`global.json`](../../global.json); currently `10.0.403`, patch roll-forward within its feature band |
| Python | 3.11 or newer |
| Git | Installed and available on `PATH` |
| C/C++ | Apple Clang from Xcode Command Line Tools or Xcode |
| CMake | 3.20 or newer |
| Ninja | Installed and available on `PATH` |
| Sandbox | `/usr/bin/sandbox-exec` present for real resource reads |
| NuGet | Access to configured feeds or a complete local source/cache |

The declared macOS minimum is a property of the current bundle, not proof of compatibility on any earlier version. The SDK version is selected by the repository's checked-in policy; do not quietly change it to match an unrelated SDK installed on your machine.

Run these checks in Terminal:

```sh
uname -m
sw_vers -productVersion
xcode-select -p
xcrun --find clang

dotnet --info
python3 --version
git --version
cmake --version
ninja --version

test -x /usr/bin/sandbox-exec && echo 'sandbox-exec available'
command -v file
command -v lipo
command -v nm
command -v otool
```

Expected architecture for this guide: `arm64`. A missing command is a prerequisite failure, not a reason to edit the application to bypass a check. Install the missing tool from its official distribution or your trusted package manager, then repeat the checks.

**Do not disable macOS security settings to make the worker run.** If `sandbox-exec` is unavailable or the sandbox fails to start, the correct outcome is a clear failure and a documented investigation.

## 2. Prepare a clean workspace

The project expects source dependencies **beside** its own directory. A typical layout is:

```text
workspace/
├── WolvenKit.Avalonia/               # Your copy of this repository
├── upstream/                          # Pinned original WolvenKit checkout
├── native-audit/
│   └── candidate-A/                   # Pinned WolvenKit Kraken checkout
│       └── simde/                     # Pinned SIMDe submodule
└── packages/                          # Optional local NuGet cache (ignored)
```

The checkout names matter to the **default** build layout. They are local dependency directories, not part of the WolvenKit Avalonia Git repository.

### Clone and pin the original sources

Starting in the directory that contains `WolvenKit.Avalonia/`:

```sh
git clone https://github.com/WolvenKit/WolvenKit.git upstream
git -C upstream checkout c6065b22f70cb0a53913f5440d112ab1b7dd00a4

mkdir -p native-audit
git clone https://github.com/WolvenKit/kraken.git native-audit/candidate-A
git -C native-audit/candidate-A checkout f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1
git -C native-audit/candidate-A submodule update --init --recursive
```

Confirm pinned revisions:

```sh
git -C upstream rev-parse HEAD
git -C native-audit/candidate-A rev-parse HEAD
git -C native-audit/candidate-A/simde rev-parse HEAD
```

The expected SIMDe revision is `e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b`. Review any mismatch or missing submodule rather than building with different vector headers. More provenance information is in [Dependencies](../dependencies.md).

> **Important:** `upstream/` and `native-audit/` are read-only inputs to this workflow. The build uses its own generated/staging directories. Do not modify the original checkouts or copy their entire trees into the Avalonia source folder.

## 3. Make NuGet restore reproducible

The build uses the NuGet sources configured for your SDK/environment. The default local package cache is `../packages/`, and HTTP cache data is stored under `.http-cache/`. Both are excluded from the source repository.

You may choose other **writable** locations with these environment variables:

```sh
export NUGET_PACKAGES="/absolute/path/to/nuget-package-cache"
export NUGET_HTTP_CACHE_PATH="/absolute/path/to/nuget-http-cache"
```

Paths may contain spaces when properly quoted. A package cache is not the same as a NuGet package feed; the cache must already contain the exact required versions to work without network access.

### Example: offline source

If you maintain a complete local folder feed containing the required `.nupkg` files, select it explicitly:

```sh
export RestoreSources="/absolute/path/to/local-nuget-source"
export NUGET_PACKAGES="/absolute/path/to/writable-package-cache"
export NUGET_HTTP_CACHE_PATH="/absolute/path/to/writable-http-cache"
```

The build must still resolve the exact packages declared by the source projects. An offline restore can fail if the folder feed is incomplete. Do not add passwords/tokens to these examples, or commit private feed URLs or credentials to Git.

## 4. Build the developer application

Change directory into the owned project:

```sh
cd "/absolute/path/to/workspace/WolvenKit.Avalonia"
```

Run:

```sh
python3 scripts/wolvenkit.py build
```

The build is intended to:

1. Check platform, toolchain and exact upstream/native source pins.
2. Build the original required Core/RED4 assemblies in local output rather than changing the upstream checkout.
3. Generate the metadata-only `Cp77ProjectState.g.cs` from the pinned upstream declaration.
4. Generate decoder-only native code and build the project-owned guarded C++ boundary.
5. Build worker, supporting assemblies and Avalonia desktop components.
6. Stage the developer bundle and its expected runtime/native dependencies.

Project source generators and output directories are documented in [Dependencies](../dependencies.md). Avoid hand-editing generated code to work around a build error.

### Build output

```text
artifacts/
├── upstream-build/                   # Local original assembly build products
└── phase2/
    └── macos-arm64/
        └── WolvenKit.app/            # Developer app bundle
```

`phase2` is a retained historical artifact-directory name for build compatibility; the product is **WolvenKit Avalonia**.

Close any running instance of the workbench before rebuilding its staged bundle. Do not consider a leftover app from an earlier successful run proof that the current source compiled.

## 5. Inspect the output

After a successful build:

```sh
python3 scripts/wolvenkit.py verify
```

This command is documented to inspect the staged ARM64 bundle, worker and relevant native/runtime dependencies. It should work without local game archives or historical audit reports.

**What `verify` does not establish:** it is not the full native-corpus suite, not a complete end-to-end gameplay/mod test and not a security proof against arbitrary malicious inputs.

## 6. Start the workbench

Launch with an empty workspace:

```sh
python3 scripts/wolvenkit.py run
```

The app can open without the game installed. To request a particular archive at startup:

```sh
python3 scripts/wolvenkit.py run "/absolute/path/to/local.archive"
```

In the GUI, use **Add Archive…** or **Cmd+O** to select a file. Browsing and CR2W inspection are read-only. To create a `.cpmodproj`, use a **separate writable project directory** outside the game installation and outside the `upstream/` / `native-audit/` source checkouts.

The worker uses the currently validated macOS `sandbox-exec` backend. A sandbox-start failure should be diagnosed, **not bypassed by launching the reader unsandboxed**.

## 7. Run developer tests

### Solution and IDE build

After the bootstrap build has prepared generated source and upstream assemblies:

```sh
dotnet sln WolvenKit.Avalonia.slnx list
dotnet build WolvenKit.Avalonia.slnx -c Release -m:1 -nodeReuse:false
```

Open `WolvenKit.Avalonia.slnx` in JetBrains Rider after this bootstrap. Rider may need a project reload after code generation or external filesystem changes. The direct solution build is **not** a replacement for the complete source/native bootstrap performed by the wrapper.

### Full regression: optional local game inputs

The full regression additionally requires:

- `content/basegame_2_mainmenu.archive`.
- `ep1/lang_en_text.archive`.
- The matching manifest `../evidence/kraken-arm64/segments.tsv`.

The two archives belong to a **local Cyberpunk 2077 macOS `archive/Mac` directory**. The manifest is a locally maintained test input separate from this repository.

When these inputs are available and authorized:

```sh
python3 scripts/wolvenkit.py test --game-root "/absolute/path/to/Cyberpunk 2077/archive/Mac"
```

Without them, the full suite must be described as **BLOCKED**, not simulated by a smaller synthetic-only test. The tests should not modify game files. Detailed coverage and logging are described in [Development workflow](../development/workflow.md).

## 8. Troubleshooting

| Symptom | Likely cause / next step |
| --- | --- |
| Wrong `dotnet` SDK selected | Inspect `dotnet --info` and [`global.json`](../../global.json). Install the matching ARM64 SDK; do not modify the pin arbitrarily. |
| Missing `../upstream` or `../native-audit/candidate-A` | Check the sibling layout and exact commit hashes; do not copy just a few guessed DLLs. |
| SIMDe revision or submodule missing | Run the pinned checkout's `submodule update`, inspect the resulting revision and stop on mismatch. |
| NuGet restore fails | Check configured sources, cache permissions, exact package versions and whether an offline source is complete. Do not post credentials in issue logs. |
| Generated metadata source missing in Rider | Run the bootstrap build; this file is intentionally untracked and generated from upstream. Reload the solution afterward. |
| Native compile fails | Confirm Apple Clang/CMake/Ninja, output path permissions and the pinned Kraken/SIMDe sources. Check the current native build log, not a stale successful artifact. |
| Sandbox worker refuses to start | Confirm `sandbox-exec` exists and worker/runtime files are staged. Preserve the failure and investigate the declared read roots; never fall back to unrestricted archive parsing. |
| Resource cannot be opened | Confirm the selected archive exists and is readable. Some legitimate resources exceed size/depth/memory limits; an input format or codec issue requires a separate report. |
| Project directory is rejected | Use a dedicated writable location outside game/source roots. Rejections of symlinks, protected roots and invalid paths are intentional safeguards. |
| `verify` fails after build | Inspect new output logs and native architecture/dependency checks. The build may have failed while an older bundle remained on disk. |

### Collecting a useful diagnostic report

Include your macOS version, architecture, selected SDK, exact command, observed exit code and a sanitized error excerpt. Keep logs under ignored `evidence/local-runs/` or another local diagnostic directory. Remove private paths, tokens, feed credentials and game content before sharing.

If you are changing the build scripts, use a **fresh output directory** and a source-only checkout to verify missing-input diagnostics. Avoid deleting historical evidence or modifying pinned external repositories.

## Related documentation

- [README](../../README.md) — purpose, capabilities and usage.
- [Dependencies and provenance](../dependencies.md) — precise source inputs and reuse.
- [Development workflow](../development/workflow.md) — checks, full regression, evidence and generated-file rules.
- [Architecture](../architecture/overview.md) — worker protocol, platform boundaries and resource limits.
- [Contributing](../../CONTRIBUTING.md) — project conventions and review expectations.
