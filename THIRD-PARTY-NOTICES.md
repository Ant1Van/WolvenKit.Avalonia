# Third-Party Notices and Provenance

`WolvenKit.Avalonia` is a cross-platform Avalonia port of the original [WolvenKit](https://github.com/WolvenKit/WolvenKit) desktop application for Cyberpunk 2077 modding. It incorporates source code, resources, and libraries from the following upstream and open-source projects.

## Internalized Upstream Source Provenance

| Component | Upstream Repository | Origin Commit / Revision | License | Location in This Repository |
| --- | --- | --- | --- | --- |
| Original WolvenKit (`Core`, `RED4`, `Common`, `Modkit`, `App` sources, lookup `.kark` dictionaries, template files, `TaskBarIcon.ico`) | [WolvenKit/WolvenKit](https://github.com/WolvenKit/WolvenKit) | `8597a211b1d19d25a667489185843fffccd26322` | GPL-3.0 (`WolvenKit.Core` & `WolvenKit.RED4` also carry MIT package metadata) | `src/WolvenKit.Core/`, `src/WolvenKit.RED4/`, `src/WolvenKit.Common/`, `src/WolvenKit.Modkit/`, `src/WolvenKit.App/`, `src/WolvenKit.Desktop/Assets/WolvenKit.ico` |
| Kraken / Ooz decompressor & compressor (19 C++/H source files, excluding disassembly notes) | [WolvenKit/kraken](https://github.com/WolvenKit/kraken) (derived from Powzix/ooz) | `f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1` | GPL-3.0-or-later (`Copyright (C) 2016, Powzix`) | `native/third_party/kraken/` |
| SIMDe (SIMD Everywhere x86/SSE/SSE2 compatibility headers for ARM64) | [simd-everywhere/simde](https://github.com/simd-everywhere/simde) | `e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b` | MIT (`Copyright (c) 2017 Evan Nemerson`) | `native/third_party/simde/` (includes `COPYING`) |

## Notable Managed NuGet Dependencies

All managed packages are restored automatically via NuGet during `dotnet build` / `dotnet publish`:

- **Avalonia** (`Avalonia`, `Avalonia.Skia`, `Avalonia.HarfBuzz`, `Avalonia.Themes.Fluent`, `Avalonia.Native`, `Avalonia.Win32`, `Avalonia.X11`) — MIT
- **CommunityToolkit.Mvvm** — MIT
- **SkiaSharp** — MIT
- **BCnEncoder.Net** — MIT
- **SharpGLTF.Core** / **SharpGLTF.Toolkit** — MIT
- **Microsoft.ClearScript.V8** (+ platform-conditional `Microsoft.ClearScript.V8.Native.*`) — MIT
- **NVorbis** — MIT
- **Microsoft.EntityFrameworkCore.Sqlite** / **SQLitePCLRaw.lib.e_sqlite3** — MIT / Apache-2.0
- **AutomaticGraphLayout** (MSAGL) — MIT
- **Octokit** — MIT
- **DynamicData** / **Splat** — MIT
- **Serilog** — Apache-2.0
- **YamlDotNet** — MIT
- **K4os.Compression.LZ4** — MIT
- **Semver** — MIT
- **DiscordRichPresence** — MIT

## Redistributable Native Binaries in `src/WolvenKit.Core/lib/`

Carried verbatim from pinned `WolvenKit/WolvenKit` (`8597a211b1d19d25a667489185843fffccd26322`) and packaged strictly for their matching x64 target platforms in `WolvenKit.Desktop.csproj`:

- Windows x64: `kraken.dll`, `wwtools.dll`
- Linux x64: `libkraken.so`, `libwwtools.so`

On macOS ARM64 and Linux ARM64, the application builds and uses `libwkcodec` from `native/` instead of the x64 binaries above.
