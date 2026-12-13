# Development workflow

This guide covers the daily development cycle for WolvenKit Avalonia: source setup, building, targeted checks, full real-input regression, generated files, changes to upstream dependencies and evidence hygiene.

For a new machine, **start with [Build on macOS ARM64](../building/macos-arm64.md)**. The procedures below assume the required source checkouts and SDK/toolchain have already been prepared.

## 1. Start from a known repository state

Before editing, verify that you are in the **owned** repository, not the original upstream WolvenKit checkout:

```sh
git rev-parse --show-toplevel
git status --short
git remote -v
```

The expected Git root is the directory containing `WolvenKit.Avalonia.slnx`. The original `upstream/`, Kraken/SIMDe checkouts and game files are **siblings or other external inputs**, not directories whose changes should be included in your patch.

The repository is allowed to be local-only. Do not create a remote or push changes without an explicit publication decision.

### Code ownership boundaries

- **Owned code:** `src/`, `native/`, `tests/`, `scripts/`, solution/build configuration and maintained documentation.
- **Linked upstream code:** source files compiled from pinned WolvenKit revisions, including selected metadata and hashing components. Preserve their source and provenance.
- **Generated code:** local metadata fragment and decoder-only output. Regenerate from pinned inputs; do not manually patch generated files.
- **Historical/local evidence:** logs, audits, screenshots, corpus metadata and preserved snapshots. Keep these out of public Git and do not overwrite them during routine runs.

## 2. Build, check and launch

The main command surface is [`scripts/wolvenkit.py`](../../scripts/wolvenkit.py):

```sh
python3 scripts/wolvenkit.py build
python3 scripts/wolvenkit.py verify
python3 scripts/wolvenkit.py run
```

`build` prepares the source/native dependencies and stages a developer application. `verify` inspects the staged output and its expected architecture/runtime components. `run` launches the workbench. An ordinary build/verify should not depend on having Cyberpunk 2077 installed.

The staged macOS developer bundle is currently located at:

```text
artifacts/phase2/macos-arm64/WolvenKit.app
```

The `phase2` path remains for compatibility with the existing build layout; it does not mean that current changes are restricted to an earlier phase. Generated binaries and packages are ignored by Git.

### Direct solution build

After a successful bootstrap, you can inspect and build the solution:

```sh
dotnet sln WolvenKit.Avalonia.slnx list
dotnet build WolvenKit.Avalonia.slnx -c Release -m:1 -nodeReuse:false
```

The solution build expects generated metadata and original Core/RED4 output to be available. Running `dotnet build` on a completely fresh checkout **without the bootstrap** may fail for an entirely different reason than an application source error.

For IDE use, open `WolvenKit.Avalonia.slnx` in Rider after bootstrap. Let the IDE reindex externally changed files and review local Git diffs when agents or scripts edit the same working tree.

## 3. Choose the right level of testing

| Level | Inputs | Question it answers |
| --- | --- | --- |
| Whitespace / source syntax | Owned source only | Are there obvious formatting or parsing errors? |
| Ordinary build | Pinned source dependencies and packages | Does the application compile and stage on the current host? |
| Staged output verification | A completed build | Are expected native/runtime assets and architectures present? |
| Focused managed test | Built projects and required test fixtures | Does a specific code path behave as intended? |
| Native boundary test | Native build/toolchain; sometimes synthetic input | Do the local decoder boundary contracts hold for the tested cases? |
| Full regression | Pinned sources, local game archives and corpus manifest | Does the selected original-content corpus still parse/decode with the known worker pipeline? |
| OS-specific security/runtime | The actual target OS and sandbox | Do permission, lifecycle and native runtime guarantees hold on that target? |

A result from one level must not be described as a pass of a more demanding level. In particular, **a managed cross-build is not a Linux/Windows sandbox runtime pass**.

### Quick source checks

Before staging changes:

```sh
git diff --check
```

Check the owned Python scripts without creating `__pycache__` or `.pyc` files:

```sh
python3 - <<'PY'
import ast
from pathlib import Path

paths = [*Path("scripts").glob("*.py"), Path("native/prepare_decoder.py")]
for path in paths:
    ast.parse(path.read_text(encoding="utf-8"), filename=str(path))
print(f"Parsed {len(paths)} Python files")
PY
```

This check is **syntax only**; it does not validate command behavior, imports, platform access or all runtime dependencies.

### Focused managed tests

After bootstrap, list available tests before choosing a filter:

```sh
dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release --list-tests
```

A focused example using a class filter:

```sh
dotnet test tests/WolvenKit.Tests/WolvenKit.Tests.csproj -c Release --filter FullyQualifiedName~ProjectStoreTests
```

Some tests expect built worker/process fixtures or local real-input paths. A focused test may still need the preparation performed by the normal build wrapper. Don't disable setup assertions or silently substitute mocks for required integration inputs.

## 4. Full regression: real Cyberpunk 2077 inputs

The full regression has additional local prerequisites, which are **not tracked in the public Git repository**.

### Required archive files

The test suite uses these files under an authorized macOS Cyberpunk 2077 `archive/Mac` directory:

```text
content/basegame_2_mainmenu.archive
ep1/lang_en_text.archive
```

It also uses a matching decoder corpus manifest located in the surrounding local audit workspace:

```text
../evidence/kraken-arm64/segments.tsv
```

The manifest describes the known segments/offsets and expected outcomes for regression. It is not a replacement for the actual archive bytes. Different game updates can change the inputs and legitimately invalidate historical hashes.

### Run the suite

```sh
python3 scripts/wolvenkit.py test --game-root "/absolute/path/to/Cyberpunk 2077/archive/Mac"
```

The wrapper also supports the documented default Steam game location. If you use a different installation, supply an absolute game-root path or `WK_GAME_ROOT` according to the current script's supported behavior.

The expected coverage established in the earlier macOS development baseline included 52 managed tests, native boundary/ASan checks and a 1,025-segment corpus, of which 904 segments were compressed, together with repeated decoder calls. **Those counts are historical evidence, not a guarantee that the next run will have identical totals.** Record the actual counts, failures and skipped cases for every fresh run.

Native ASan runs have historically used `detect_leaks=0`, together with project-owned native live-allocation accounting. This does **not** constitute a completed LeakSanitizer proof. Do not rewrite the description to say "leak free" without separate evidence.

### Interpreting outcomes

Use precise statuses:

- **BUILD PASS** — compilation/staging succeeded, not necessarily runtime functionality.
- **TEST PASS** — a named test suite executed and passed; state its scope and platform.
- **RUNTIME PASS** — an actual worker/UI scenario ran successfully on the named OS/architecture.
- **BLOCKED** — a required input/tool/environment was missing or unavailable; give the exact reason.
- **NOT TESTED** — a scenario was not attempted; do not convert that into a pass.
- **FAIL** — the attempted behavior did not meet its acceptance criteria; retain the error.

An absent archive or corpus should produce **BLOCKED** for the full test route. A synthetic probe can test a sandbox policy but cannot stand in for real CR2W decoding.

## 5. Generated code and external source inputs

Two categories of code are derived from pinned external sources:

### Managed project metadata

The desktop build uses the full upstream `Cp77Project` in the portable App project. Earlier build evidence may reference the retired metadata fragment generated by [`scripts/prepare_reuse.py`](../../scripts/prepare_reuse.py).

The generated file is intentionally excluded from Git. If it is missing after cloning, run the documented bootstrap build. If the output changes unexpectedly, inspect the upstream pin and generator before accepting the change.

### Native decoder

[`native/prepare_decoder.py`](../../native/prepare_decoder.py) creates the decoder-only native translation unit/headers from pinned Kraken and SIMDe sources. CMake compiles the derived source together with the owned boundary.

The decoder is not a drop-in universal library: native builds and safety validation are platform/architecture-specific. Do not copy a `.dylib` into a Linux/Windows output directory, disable guard checks or replace a decoder pin without review.

### Changing upstream pins

Use the full procedure in [Dependencies](../dependencies.md#updating-a-dependency). Pin changes may affect hash dictionaries, CR2W type behavior, ABI, build output, licensing or reproducibility.

## 6. Debugging historical Worker fixtures

For the normal Desktop path, see [in-process Reader](../architecture/reader-in-process.md). A historical Worker operation crosses these boundaries:

```text
Avalonia UI -> Presentation -> Application/WorkerClient
  -> sandboxed Worker process -> ArchiveSession -> RED4 reader/codec
  <- bounded framed JSON response <-
```

When debugging, preserve these properties:

- Only selected local archives are granted read access to the macOS worker under the current policy.
- No raw native decoder is loaded in the GUI process.
- Worker **stdout is IPC**, not a safe place for debug logging.
- Resource limits and timeouts remain active; do not raise them merely to hide a failing case.
- Crash, cancellation, timeout and missing sandbox errors must leave the desktop process usable.

For suspected memory or native failures, start with a synthetic boundary test and capture the exact failed input shape and error. Avoid using a real game archive as a writable target or publishing raw resource bytes.

## 7. Filesystem and project-data safety

`ProjectStore` can explicitly create and save project metadata, while game resource reads remain read-only. The system protects known game/archive and source checkout directories and rejects unsafe traversal/symlink/path cases.

When changing path logic:

1. Add synthetic fixtures **outside** the game directory and outside pinned source checkouts.
2. Cover normal names, Unicode/spaces, attempted traversal, symlink aliases and protected root overlap.
3. Keep save side effects explicit and preserve unknown XML metadata where supported.
4. Validate a legitimate create/save/reopen flow and denied writes with focused tests.
5. Recheck that a clean source checkout does not depend on private historical marker files for path protection.

These safeguards mitigate common mistakes and attacks. An optimistic metadata fingerprint check is not a full filesystem-level compare-and-swap guarantee under arbitrary concurrent writers.

## 8. Evidence and reproducibility

Ordinary build and test logs are stored under ignored local paths such as:

```text
evidence/local-runs/<run-id>/
```

The project has historical audit reports and snapshots outside the public source set. They should be preserved separately when validating past results, but **new contributors should not need them to perform an ordinary build**.

For meaningful test reports, record:

- Host OS, architecture, SDK/compiler/tool versions.
- Source/dependency commit hashes and whether checkouts were clean.
- The exact command/arguments and working directory.
- Exit code, managed test count, native test/corpus scope and relevant errors.
- Which archives/fixtures were required, without copying their content.
- Whether a result was a fresh run or a reference to historical evidence.

Never overwrite old evidence to make a report appear successful. A fresh log directory is better than an ambiguous recycled filename.

## 9. Documentation and source changes

The public `docs/` tree is for **maintained project documentation**: architecture, setup, dependency provenance, developer workflow and roadmap. Internal agent plans, audits, brainstorming notes and generated progress reports belong **outside the Git root**.

When editing docs:

1. Identify the source file, script or test that owns the documented behavior.
2. For a CLI command, confirm its real arguments, prerequisites, expected output and failure behavior.
3. Use support wording that reflects what ran, on which OS, and with what inputs.
4. Check every relative link and anchor from the published source tree, not from a local workspace containing private files.
5. Update docs in the same change that alters a contributor-facing command or feature.
6. Prefer short, actionable examples; use longer explanations for non-obvious platform/security boundaries.

Do not refer readers to private audit evidence as if it will exist after cloning. Replace such a link with a reproducible procedure or an appropriately sanitized summary.

## 10. Before committing or publishing

The existing local repository may contain development history; its visibility and publication status must be checked separately from whether a file is currently ignored.

```sh
git status --short
git diff --check
git diff --stat
```

Review staged blobs and any history intended for sharing, not just the worktree. Confirm there are no game archives, binaries, private paths, keys, credential-bearing feeds, copied third-party sources or internal agent reports in the candidate. Preserve correct contributor identity in Git metadata; do not invent an author name or email for automated commits.

**Local development does not imply permission to push or publish.** The licensing/provenance review in [Dependencies](../dependencies.md) remains a separate release gate.

## Further reading

- [README](../../README.md) — purpose, current features and limits.
- [macOS ARM64 setup](../building/macos-arm64.md) — toolchain, pins, package restore, build/run.
- [Architecture](../architecture/overview.md) — module relationships and security boundary.
- [Dependencies and provenance](../dependencies.md) — original code, native generation and licensing.
- [Contributing](../../CONTRIBUTING.md) — code conventions and review expectations.
