# In-process Reader migration · implementation checkpoint

This checkpoint uses upstream `c6065b22f70cb0a53913f5440d112ab1b7dd00a4` and Avalonia baseline `aaa872329a9bcfedcc4ff1923f1c7715c9d45c8c`. The application starts a Generic Host, resolves its main window from the host, and loads the original CRUID and hash services on the deferred startup thread. The normal Desktop opens archives and documents in-process. Asset Browser uses the manager’s source cache and original game and mod roots. Its search predicates come from the pinned Asset Browser. The normal macOS bundle omits the Reader Worker and its launchers.

## Source provenance

| Avalonia source | Pinned source and adaptation |
| --- | --- |
| `src/WolvenKit.Common/WolvenKit.Common.csproj` | Linked `WolvenKit.Common` source and embedded resources. This includes unmodified `HashService`, `CRUIDService`, `Red4ParserService`, their interfaces, and supporting models. |
| `src/WolvenKit.Modkit/Managers/ArchiveManager.cs` | Full original `WolvenKit.Modkit/Managers/ArchiveManager.cs`. Dropped an unused using from the desktop build and selected the physical `archive/Mac` or `archive/pc` directory for archive discovery. The pinned Core and RED4 assemblies provide the actual archive and CR2W readers. |
| `src/WolvenKit.App/WolvenKit.App.csproj` | Links the original `ArchiveManagerLoader`, `ProjectManager`, `HashServiceExt`, archive models and settings dependencies. The original App project targets Windows and includes WPF dependencies. |
| `src/WolvenKit.App/Services/AppArchiveManager.cs` | Full original service with platform adaptations for the install root and path separators in the mod tree. |
| `src/WolvenKit.App/Models/ProjectManagement/Project/Cp77Project.cs` | Full original project model from the same upstream path. The shell's `FileScanIgnoredExtensions` declaration and the collection extension `AddRange` are included from the original source in partial files. |
| `src/WolvenKit.App/Helpers` and `Services` | `DispatcherHelper` uses Avalonia's timer for the original repeating action lifecycle. `ISettingsManager` and `SettingsManager` use Avalonia color APIs and the port's application-data directory. `ArchiveXlHelper` uses the dictionary indexer after insertion in place of the HelixToolkit extension. |
| `src/WolvenKit.Desktop/GenericHost.cs` | Original Reader and Project service lifetimes from `WolvenKit/GenericHost.cs`, with Avalonia notification and window integration. The original AppHookService and its ink save hook are linked from upstream. |

The direct build probe for the unmodified Modkit project had no Common project reference in its restore graph on the Mac. The same graph included `Microsoft.ClearScript.V8.Native.win-x64` at 7.4.5. The portable projects compile the required original source while retaining the expected runtime namespaces and modest dependency set.

## Checks and remaining cutover

- Tests resolve `IArchiveManager` and `IAppArchiveManager` to one object, resolve the same original `HashServiceExt` and `ProjectManager` per host and check the transient parser and loader.
- The stored CR2W fixture is read and parsed through the Host, with matching SHA-256 and `gameAreaResource` type. An installation fixture verifies base and EP1 coexistence and EP1 lookup precedence.
- The ARM64 codec test uses original `Oodle` and `KrakenNative` with the port's existing native backend to load pinned dictionaries, check a compressed Steam segment by hash, and parse real Base and EP1 resources in one host. This test runs under the managed test host. Startup of the bundled macOS application also reaches the deferred-service completion marker in a disposable profile. Actual Windows Oodle and Linux runs require platform runtime validation.
- The A05 importer loads the same `libwkcodec.dylib` bytes from the app's native directory. SQLite, Keychain, HMAC, manifests, snapshots and database query implementation remain as exercised in the accepted A05 baseline. A fixture verifies that direct lookup and the original Resources projection choose different origins after a mod reload. Desktop published relationship results now resolve through the original `SourceCache.Connect().TransformMany(...)`. The verified A05 ZIP and SQLite format are reused as inputs.
- The Avalonia view retains its existing pagination, scopes and A05 commands. Rows in Direct Reader use live `IGameFile` instances from the manager. The production path has no disk catalogue projection or background Worker indexing.
- Published A05 queries use the pinned `SourceCache` projection. Both directions of `Retry live` and new snapshot generation read imports from the original RED4 readers in-process, preserving the verified A05 evidence and SQLite schema.
- Historical IPC, DTO traversal and sandbox regression fixtures are still in the repository. The separate Encoder IPC build still carries its transitional components. Desktop runtime verification on Windows and Linux and the full owner A05 acceptance matrix remain open. The paired Release measurements and macOS acceptance profile are recorded in the [macOS acceptance guide](reader-acceptance-macos.md).

Full serial macOS regression with the official Resources ZIP, raw Resources SQLite and A04 input recorded 192 PASS, 1 FAIL and 26 SKIP. The single failure was the baseline Inspector assertion on `VerifiedNavigationPaths`. The ASan boundary test and the 1025-segment corpus passed. The subsequent focused run covering the two real archive resources, A05 and the original project lifecycle had 26 PASS. Logs are under `evidence/local-runs/reader-desktop-regression-serial` and `evidence/local-runs/reader-desktop-startup`.

## Document viewers

The portable `PaneViewModel` and `DocumentViewModel` bases link to upstream. The document portion of `AppViewModel`, original document factories, `RedDocumentViewModel`, `RDTDataViewModel` and the reader paths of `ChunkViewModel` carry the pinned document lifecycle and property traversal into the Desktop window. The Avalonia tree binds `TVProperties`, selection and expansion. Search uses the original RED type, descriptor and value matching. The original project lookup, extraction, parsing and embedded-file cache are in `GetFileFromDepotPath` and `GetFileFromDepotPathOrCache`.

The owner approved deferring unsupported visual viewers while their platform implementations are pending. `PopulateItems()` keeps its root and embedded iteration, tab creation conditions and integration calls. The original mesh, entity and world preview creation needs WPF Media3D and `HelixToolkit.Wpf.SharpDX`. The compile probe reports CS0234 and CS0246. The original branch locations are upstream `RedDocumentViewModel.cs` at lines 315, 441 and 453 and `RDTMeshViewModel.cs` at lines 11–20 and 255.

```sh
dotnet build evidence/local-runs/reader-document-viewer/DocumentViewer.csproj -c Release \
  -p:PinnedSource="$(cd ../upstream && pwd)"
```

For textures, the original `RDTTextureViewModel` calls `RedImage.FromRedClass` and `RedImage.GetPreview`. The latter calls into `DirectXTexNet.TexHelper`. The pinned distribution ships only a Windows x64 implementation. The macOS ARM64 reproduction is under `evidence/local-runs/reader-document-cutover/directxtex`. Copy the two pinned DLLs from `../upstream/WolvenKit.Common/lib/` into a temporary copy of that directory and run `dotnet run --project TextureViewer.csproj -c Release`. The probe records the inner `FileLoadException`. Visual integration points remain present for the viewer port. The same backend remains part of `RedImage`.

`GameInstallationPath` handles the bundle executable in `Cyberpunk2077.app/Contents/MacOS` and the original `bin/x64` layout. Base and mod roots use the same directory resolution. The macOS installation test uses a bundle-shaped fixture.

## macOS application check

The direct test bundle used a disposable profile with the existing Steam installation and one stored fixture archive. The normal Avalonia window opened `gameAreaResource`, found Herrera texture hash `3536239982910590909` in All Sources, and opened it as `CBitmapTexture`. The property tree exposed `renderResourceBlob`. The Buffers tab showed one buffer with 21,872 memory bytes and 21,647 disk bytes. Switching the window back to the first document retained its parsed data. The Game folder root displayed `base`, `engine` and `ep1`.

The package, Desktop dependency manifest, process tree and application trace showed no Reader Worker, launcher, child process or IPC. See `evidence/local-runs/reader-document-cutover/mac-direct-*.log`.

## Verification status

The focused macOS run passed 77 tests and skipped two optional legacy-worker cases. This included the pinned native dictionaries, real Base and EP1 resources, the stored fixture, the Herrera texture and buffer, document lifecycle, project compatibility and A05 with both the verified Resources ZIP and raw database.

The extended macOS regression passed 196 tests, failed three historical Worker tests and skipped 23. The timeout test passed on isolated serial retest. The old cold catalogue fixture and the old Inspector's `VerifiedNavigationPaths` assertion also failed on serial retest of the unmodified baseline using the same Worker and supervisor fixtures. The new direct Desktop path does not call those legacy routes.

Normal packaging and `scripts/verify.py` passed. Self-contained managed publish passed for `osx-arm64`, `win-x64`, `linux-arm64` and `linux-x64`. The dependency manifest in each publish omits the Reader Worker and Sandbox. Avalonia warns AVLN3001 for independent XAML URI loading of `MainWindow`, which the Desktop creates through the Generic Host. The normal startup and document views were exercised on macOS.

The Windows and Linux Desktop runtimes and native A05 remain open. The existing authenticated A05 key and local archive identity providers are macOS ARM64 only. The available historical Linux ARM64 decoder exports `Kraken_Decompress` and lacks `WK_ResourcesDecompress`. It cannot establish Linux A05 codec acceptance.

## Project opening compatibility

The owner approved the original automatic legacy migration on 27 November 2026. The Desktop Host supplies the original `ProjectManager` to the existing Explorer filesystem layer. Original `LoadAsync` opens the project and attaches its `FileSystemArchive`, and explicit save uses the original `SaveAsync`.

`ReaderProjectLifecycleTests.DesktopOpenUsesOriginalManagerAndAutomaticallyMovesLegacyScripts` opens a disposable project through the same Host services as the Desktop window. It verifies that opening moves `source/scripts/example.reds` to `source/resources/example.reds` and removes the empty legacy folder. The original calls are in upstream `WolvenKit.App/Services/ProjectManager.cs` at lines 175 and 224. A separate test passes for autosaving project A when opening project B.

Run these checks using the Release build outputs in the migration worktree.

```sh
NUGET_PACKAGES="$(pwd)/../packages" dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release \
  --filter 'FullyQualifiedName~ReaderHostTests|FullyQualifiedName~ReaderProjectLifecycleTests|FullyQualifiedName~ReaderArchiveManagerTests'
```
