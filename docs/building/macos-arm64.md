# Build and run from source

This guide covers building **WolvenKit Avalonia** from source on **macOS ARM64**, as well as publishing for **Windows x64**, **Linux x64**, and **Linux ARM64**.

## 1. Prerequisites

| Platform | Required tools |
| --- | --- |
| All platforms | .NET 10 SDK matching [`global.json`](../../global.json), Python 3.11+, Git |
| macOS ARM64 | Apple Clang (Xcode Command Line Tools), CMake 3.20+, Ninja |
| Linux ARM64 | GCC or Clang (`g++`), CMake 3.20+, `make` or `ninja` (for building `libwkcodec.so`) |
| Windows x64 / Linux x64 | Uses upstream `kraken.dll` / `libkraken.so` (and `oo2ext_7_win64.dll` from the game on Windows) |

## 2. Prepare the workspace layout

Place this repository beside the pinned upstream and Kraken checkouts:

```text
workspace/
├── WolvenKit.Avalonia/               # This repository
├── upstream/                         # Pinned original WolvenKit checkout
├── native-audit/
│   └── candidate-A/                  # Pinned WolvenKit Kraken checkout
│       └── simde/                    # Pinned SIMDe submodule
└── packages/                         # Optional local NuGet cache (ignored)
```

Clone and check out the exact pinned revisions from the parent `workspace/` directory:

```sh
git clone https://github.com/WolvenKit/WolvenKit.git upstream
git -C upstream checkout 8597a211b1d19d25a667489185843fffccd26322

mkdir -p native-audit
git clone https://github.com/WolvenKit/kraken.git native-audit/candidate-A
git -C native-audit/candidate-A checkout f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1
git -C native-audit/candidate-A submodule update --init --recursive
```

Expected SIMDe revision: `e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b`.

> **Important:** `upstream/` and `native-audit/` are read-only build inputs. Do not modify them directly.

## 3. Build, verify, and run on macOS ARM64

From `WolvenKit.Avalonia/`:

```sh
python3 scripts/wolvenkit.py build
python3 scripts/wolvenkit.py verify
python3 scripts/wolvenkit.py run
```

This builds the pinned `WolvenKit.Core` and `WolvenKit.RED4` assemblies into `artifacts/upstream-build/`, compiles the native ARM64 codec `libwkcodec.dylib` (exporting `Kraken_Compress`, `Kraken_Decompress`, and `WK_ResourcesDecompress`), and stages the app bundle at:

```text
artifacts/phase2/macos-arm64/WolvenKit.app
```

## 4. Solution build and tests

The repository uses a single solution file: `WolvenKit.Avalonia.slnx`.

```sh
dotnet build WolvenKit.Avalonia.slnx -c Release -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build"
dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release \
  -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build" \
  -p:WolvenKitReaderCodec="$PWD/artifacts/build/native/libwkcodec.dylib"
```

## 5. Cross-platform publishing (Windows & Linux)

After `artifacts/upstream-build` has been built:

### Windows x64

```sh
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r win-x64 --self-contained true \
  -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build" -o artifacts/phase2/win-x64/app
```

This packages `WolvenKit.Desktop.exe` and upstream `kraken.dll`. Copy the folder to a local NTFS drive on Windows before running.

### Linux x64

```sh
dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r linux-x64 --self-contained true \
  -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build" -o artifacts/phase2/linux-x64/app
```

This packages `WolvenKit.Desktop` and upstream `libkraken.so`.

### Linux ARM64

1. Publish the self-contained managed app:
   ```sh
   dotnet publish src/WolvenKit.Desktop/WolvenKit.Desktop.csproj -c Release -r linux-arm64 --self-contained true \
     -p:WolvenKitBinaryRoot="$PWD/artifacts/upstream-build" -o artifacts/phase2/linux-arm64/app
   ```
2. On the Linux ARM64 host, build `libwkcodec.so` from `native/` and place it into `native/linux-arm64/libwkcodec.so`:
   ```sh
   cmake -S native -B /tmp/wk-native-linux-arm64 -DCMAKE_BUILD_TYPE=Release
   cmake --build /tmp/wk-native-linux-arm64 --target wkcodec boundary-tests -j"$(nproc)"
   /tmp/wk-native-linux-arm64/boundary-tests
   mkdir -p artifacts/phase2/linux-arm64/app/native/linux-arm64
   cp /tmp/wk-native-linux-arm64/libwkcodec.so artifacts/phase2/linux-arm64/app/native/linux-arm64/
   ```

## Related documentation

- [README](../../README.md)
- [Architecture overview](../architecture/overview.md)
- [Dependencies and provenance](../dependencies.md)
- [Development workflow](../development/workflow.md)
- [Contributing](../../CONTRIBUTING.md)
