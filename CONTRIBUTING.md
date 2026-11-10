# Contributing to WolvenKit Avalonia

Thanks for your interest in the project. WolvenKit Avalonia is an experimental workbench around selected upstream WolvenKit functionality. Contributions are most useful when they improve correctness, portability, safety, maintainability or the ability to reproduce a test.

**Before changing code**, read the [README](README.md), [Architecture](docs/architecture/overview.md) and [Dependencies](docs/dependencies.md). The currently validated application/runtime target is **macOS ARM64**; Linux and Windows are not yet demonstrated working targets.

This guide describes how to prepare a reviewable change. It does not imply that there is already a public contribution portal or that a pull request will automatically be accepted.

## What to work on

Good early contributions include:

- Reproducing and narrowing a bug in archive browsing, project handling, IPC or typed property inspection.
- Improving tests around existing behavior, especially error paths, cancellation and resource disposal.
- Removing accidental platform coupling without changing the original parser or wire format.
- Making build diagnostics or developer documentation clearer and more reproducible.
- Improving English UI copy, accessibility, keyboard behavior or error reporting without a wholesale redesign.
- Investigating Linux/Windows feasibility **with distinct build/test/runtime evidence**, not unsupported compatibility claims.

Consult the [Roadmap](docs/roadmap.md) before starting large features. For broad refactoring, changes to upstream pins, native decoder modifications or changes to the sandbox model, propose the scope and testing strategy first.

## Development setup

### Operating system and prerequisites

macOS ARM64 is the reference development environment. Follow [Build on macOS ARM64](docs/building/macos-arm64.md) to install tools and supply sibling dependency checkouts. You need the pinned upstream WolvenKit, Kraken and SIMDe sources; a clone of this repository alone does not contain them.

From the project root, the documented entry points are:

```sh
python3 scripts/wolvenkit.py build
python3 scripts/wolvenkit.py verify
python3 scripts/wolvenkit.py run
```

An ordinary build should not require a game archive. Opening real game resources, and the full regression suite, require authorized local inputs. Never upload game content to make a test pass.

### JetBrains Rider

1. Complete the initial build so generated project metadata and Core/RED4 outputs exist.
2. Open `WolvenKit.Avalonia.slnx` in Rider.
3. Let Rider restore/index the project. Check the solution and project references rather than treating a missing generated file as a handwritten-source error.
4. Run the same documented build/test commands in Rider's integrated terminal until a dedicated IDE run configuration has been verified in your environment.
5. Use Git's local changes and diff views to review edits made by external tools. Avoid simultaneously modifying the same file in Rider and an external agent.

The solution is a development convenience; the Python build wrapper manages native generation and upstream assembly staging as well.

## Architectural rules

### Reuse the original WolvenKit implementation

Prefer calling original Core/RED4 and relevant linked sources over writing alternative resource parsers, hash algorithms or serialization rules. If an upstream behavior must be extracted, document its source path/revision and cover the preserved behavior with tests.

**Do not edit the pinned upstream or Kraken checkout in place.** Changes to owned adapters, generated-source recipes and platform integration belong here. A proposed upstream change should be planned and reviewed independently.

### Keep the worker boundary intact

- Untrusted archive input and native decoding belong in the worker, not the Avalonia process.
- The worker communicates using the current length-prefixed JSON protocol. Its **stdout is reserved for IPC frames**; diagnostic text belongs on stderr.
- Do not add a silent unsandboxed fallback if a required sandbox is unavailable.
- Preserve selected-archive access, path validation, timeouts, size/memory bounds and cleanup on cancellation or crashes.
- Do not expand filesystem/network permissions to make a failing test green without reviewing the resulting trust boundary.
- Treat a separate process as fault isolation, **not automatically an operating-system sandbox**.

See [Architecture](docs/architecture/overview.md) for the concrete limits and residual risks.

### Preserve data and format compatibility

- Do not change RED type names, resource hashes, XPath/reader-path syntax, CR2W structures or original XML serialization for cosmetic reasons.
- `.cpmodproj` metadata writes are permitted only through the explicit project operations; CR2W editing/installation is not currently supported.
- Preserve unknown project XML elements/attributes and the existing protections against writing into game, upstream or native-source directories.
- A bounded read-only document snapshot is not sufficient input for a future CR2W writer. Editing requires a separate serialization and round-trip validation design.

## Code conventions

The root [`.editorconfig`](.editorconfig) defines basic whitespace rules. These conventions apply to **project-owned** source, not unchanged linked upstream code, generated files or third-party dependencies.

| Language | Conventions |
| --- | --- |
| C# | Existing `WolvenKit.<Project>` namespaces, file-scoped declarations for named types where appropriate, PascalCase types/public members, camelCase locals/parameters, nullable enabled, explicit ownership/disposal and cancellation propagation |
| C++ | C++17, four spaces, braces, RAII, checked sizes, stable native C ABI names and no unreviewed decoder changes |
| Python | Four spaces, `snake_case`, clear failures, `pathlib.Path` for filesystem paths, subprocess argument lists instead of shell interpolation |
| CMake | Two-space indentation, target-local definitions and platform-specific logic near the affected native target |
| AXAML | Two-space indentation, preserved compiled bindings, descriptive accessibility text and UI behavior kept separate from domain logic |
| Markdown | English, actionable headings, tested commands, precise support status and links that resolve in a source-only checkout |

### C# behavior and lifetime

- Enable and respect nullability; treat null-forgiving operators as a last resort with an explanation.
- Use asynchronous APIs without blocking on `.Result`/`.Wait()` in UI or orchestration paths.
- Pass `CancellationToken` through long-running operations, and distinguish cancellation from timeout/failure in both behavior and diagnostics.
- Use `using`/`await using` and `try/finally` to dispose owned streams, worker sessions and parsed resources on success **and exception**.
- Preserve inner exceptions where a boundary translates error types. Avoid empty `catch` blocks.
- Use consistent, English-language messages for **project-authored** errors; do not reinterpret arbitrary upstream, game or OS strings as owned copy.

### Formatting scope

Format only code you own and modify, unless a broader formatting change has a clearly reviewed purpose. Keep style-only changes separate from behavior changes where practical. Do not mass-format generated decoder output or upstream-linked files.

## Testing a change

### Quick checks

After the initial bootstrap:

```sh
git diff --check
python3 scripts/wolvenkit.py build
python3 scripts/wolvenkit.py verify
```

The `verify` command inspects the staged application and native/runtime dependencies; it is **not** a substitute for running all regression cases. The development guide has a source-only Python syntax check and more targeted test options.

### Full regression with real inputs

The full suite requires two locally installed game archives and a matching native corpus manifest. If you have authorized access to them:

```sh
python3 scripts/wolvenkit.py test --game-root "/path/to/Cyberpunk 2077/archive/Mac"
```

The suite covers managed integration tests, native boundary/ASan tests, the recorded compressed-segment corpus and sandbox behavior. It may take longer and depends on local game data. **No game files should be committed, attached to reports or modified by tests.**

If you cannot run the full suite, say **BLOCKED / NOT TESTED**, explain what input is missing and report exactly what you did run. Do not replace real-input tests with a passing synthetic suite while claiming equivalent coverage.

### Tests for sensitive code

| Change area | Minimum review expectation |
| --- | --- |
| Worker/IPC | Framing, invalid input, cancellation, timeout, worker crash, restart and stdout/stderr separation |
| Sandbox | Positive control for permitted access; negative controls for other files, writes and network; fail-closed startup and process-tree cleanup |
| Native codec | Boundary size/overflow tests, guard regions, malformed input and actual platform native-corpus checks where available |
| Project files | Format compatibility, round-trip metadata, symlink/path traversal restrictions, protected roots and conflict handling |
| Resource navigation | Hash and path identity, bounded snapshots, nested properties, reference metadata and realistic CR2W samples |
| UI | Build and inspect the changed view; exercise keyboard, empty/error/cancel states and accessibility text |
| Build scripts/docs | Verify commands in a clean or source-only tree, with spaces in paths where relevant; test missing-input errors |

## Preparing a reviewable change

A useful contribution description answers:

1. **What changed?** The problem and the affected modules, in plain English.
2. **Why?** The observed failure, compatibility issue or concrete maintenance benefit.
3. **How was it tested?** Exact commands, platform/architecture and summary of results, including blocked/skipped checks.
4. **Did dependencies or trust boundaries change?** Mention upstream pins, native code, resource permissions, IPC, external libraries and licensing implications.
5. **What remains unknown?** Known gaps, platform limitations and follow-up work.

For visible changes, add a small sanitized screenshot if it helps, but do not attach raw game archives or personal environment details. For a behavior change, include focused regression tests. For developer command changes, update the corresponding guide **in the same patch**.

## Git and generated files

Commit source, tests, maintained documentation and necessary build metadata. Keep out of version control:

- Original `upstream/` and `native-audit/` checkouts, game archives and local projects.
- Generated metadata fragments, native decoder outputs, `bin/`, `obj/`, packages and staged app bundles.
- `evidence/` logs, crash dumps, local test output, IDE caches and temporary files.
- Tokens, signing keys, private URLs, machine/user-specific paths and credential-bearing configuration.
- Internal agent plans, audits and skills, which are **not** part of the public project documentation.

`.gitignore` is a convenience, not a security scanner. Check **staged content and Git history** before sharing any repository. If the project has no remote, do not infer permission to create one or push code.

## Third-party code, licensing and attribution

This workbench uses a combination of project-owned code, original WolvenKit sources, embedded dictionaries, pinned Kraken-derived native code and packages. Their exact permissions and redistribution obligations require review. See [Dependencies and provenance](docs/dependencies.md).

Do not copy new game assets, third-party snippets, compiled libraries or generated source into the repository without checking provenance and permission. Do not remove existing license headers. Do not assume that running a decoder out of process resolves license obligations.

## Reporting problems safely

Include your OS and architecture, the command, expected and actual behavior, and a sanitized error excerpt. A minimal synthetic fixture is preferable to uploading game files. Remove personal paths, access tokens, license keys, private feed URLs and other people's data.

For potential security bugs, avoid publishing a working exploit or sensitive inputs in a general issue. Coordinate disclosure with maintainers through an appropriate private channel **once one has been established**; this repository does not currently document a guaranteed security contact.

## Documentation changes

Use the [Documentation workflow](docs/development/workflow.md#9-documentation-and-source-changes) and keep the public `docs/` directory focused on architecture, setup and development instructions. Preserve internal agent reports separately outside the Git root. Every documented command must match a real script/option, and every platform support claim needs actual validation evidence.
