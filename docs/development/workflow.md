# Development workflow

This guide covers the daily development cycle for WolvenKit Avalonia: building, verifying, running targeted and full test suites, maintaining native codecs, and keeping docs/evidence clean.

For first-time setup on macOS ARM64, see [Build on macOS ARM64](../building/macos-arm64.md).

## 1. Repository structure

`WolvenKit.Avalonia` is a standalone, self-contained repository (`WolvenKit.Avalonia.slnx`):

- `src/WolvenKit.Core`, `WolvenKit.RED4`, `WolvenKit.Common`, `WolvenKit.Modkit`, `WolvenKit.App` — internalized cross-platform WolvenKit libraries.
- `src/WolvenKit.Codec` — native Kraken/Oodle library resolver.
- `src/WolvenKit.Desktop` — Avalonia desktop shell, docking, views, dialogs, and themes.
- `native/` — CMake + Ninja native sources (`libwkcodec` and `libwwtools`) for ARM64 platforms.
- `tests/WolvenKit.Tests` — xUnit test suite organized by domain (`AudioPlayerTests`, `Cr2wEditingTests`, `DesktopShellAndDockingTests`, `DesktopToolPanesTests`, `DialogsAndInteractionsTests`, `DocumentEditorsAndGraphsTests`, `GraphEditorTests`, `ModkitCompleteTests`, etc.).
- `scripts/` — macOS bundle build, verification, and test helpers (`wolvenkit.py`).

## 2. Build, verify, and run

On **macOS ARM64**:

```sh
python3 scripts/wolvenkit.py build
python3 scripts/wolvenkit.py verify
python3 scripts/wolvenkit.py run
```

The staged developer app bundle is written to `artifacts/phase2/macos-arm64/WolvenKit.app`.

On **Windows / Linux** (or directly via .NET CLI):

```sh
dotnet build WolvenKit.Avalonia.slnx -c Release
dotnet run --project src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release
```

On **Linux ARM64**, also compile `libwkcodec.so` and `libwwtools.so` with CMake + Ninja from `native/`:

```sh
cmake -S native -B artifacts/build/native -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build artifacts/build/native
```

## 3. Running tests

Run the full managed test suite:

```sh
dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release
```

Run a focused test class:

```sh
dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release \
  --filter "FullyQualifiedName~AudioPlayerTests"
```

Run native ASan boundary tests:

```sh
cmake -S native -B artifacts/build/native-asan -G Ninja -DCMAKE_BUILD_TYPE=RelWithDebInfo -DWK_ASAN=ON
cmake --build artifacts/build/native-asan
ASAN_OPTIONS=detect_leaks=0 ctest --test-dir artifacts/build/native-asan --output-on-failure
```

## 4. Cross-platform self-contained publish

```sh
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r win-x64 --self-contained true -o artifacts/phase2/win-x64/app
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r linux-x64 --self-contained true -o artifacts/phase2/linux-x64/app
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r linux-arm64 --self-contained true -o artifacts/phase2/linux-arm64/app
```

## 5. Before committing

```sh
git status --short
git diff --check
python3 scripts/wolvenkit.py verify
```

Confirm no build artifacts, game archives, private paths, or unattributed third-party sources are staged. Update [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md) whenever vendored dependencies change.

## Further reading

- [README](../../README.md) — overview, capabilities, and platform matrix.
- [macOS ARM64 build guide](../building/macos-arm64.md) — prerequisites and troubleshooting.
- [Architecture overview](../architecture/overview.md) — module graph and native libraries.
- [Dependencies and provenance](../dependencies.md) — vendored pins and licensing.
- [Contributing](../../CONTRIBUTING.md) — coding conventions and review expectations.
