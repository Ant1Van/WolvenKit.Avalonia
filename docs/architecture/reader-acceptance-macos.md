# Reader Acceptance Guide on macOS ARM64

## Build and Profile

The standard Release is built from worktree `codex/reader-in-process`, with Core and RED4 sourced from pinned `c6065b22f70cb0a53913f5440d112ab1b7dd00a4`. Baseline comparison uses `aaa872329a9bcfedcc4ff1923f1c7715c9d45c8c`. Both builds share the exact same native decoder SHA-256.

Directory `artifacts/reader-acceptance/2026-11-27` is generated locally. Scenarios use 69 Steam archives. The isolated profile contains the installed indexed Resources 2.3.0 product and `resources.json`. Official ZIP SHA-256: `38B1DA698F9D381F1FD57DDF08B6762D5A2DD038D6AD2E719D0D4A6728C996ED`.

From the worktree root:

```sh
bash 'artifacts/reader-acceptance/2026-11-27/Start Reader Acceptance.command'
```

Close any open window before relaunching. Additional profile variants are `missing`, `damaged`, and `reload` via `WK_READER_ACCEPTANCE_VARIANT`.

## Documents from Multiple Archives

In **Asset Browser → Game**, enter each hash, click **Search**, and open the row:

| Input | Archive | What to verify |
| --- | --- | --- |
| `h:3455029899320304452` | `archive/Mac/content/basegame_2_mainmenu.archive` | `04_main_menu.areas`, root `gameAreaResource` |
| `h:15467194099957894677` | `archive/Mac/ep1/lang_en_text.archive` | Root `JsonResource`, property expansion |
| `h:3536239982910590909` | `archive/Mac/content/basegame_4_appearance.archive` | `CBitmapTexture`, `renderResourceBlob`, Buffer 0 |
| `h:2671184550619933470` | `archive/Mac/content/basegame_4_appearance.archive` | `fx_cutout.mesh`, input for A05 |

Keep the first two tabs open, switch A → B → A, expand a previously collapsed branch, and confirm other open documents remain intact. Click **Rescan**, repeat search, and close tabs.

## A05 (WolvenKit Resources 2.3.0)

1. For `h:2671184550619933470`, run context menu **Find files using this**. Expect 5 rows with archives and WolvenKit Resources status.
2. Repeat search for the mesh and run **Find used files**. Expect `4250160790755555453` (`fx_cutout.mi`) from `basegame_4_appearance.archive`.
3. For `h:17346902777860759867` (mainmenu), run **Find used files**. Expect an empty result with WolvenKit Resources status.
4. Close and relaunch offline; repeat an official query without re-downloading the database.
5. With `missing` or `damaged` profile variants, verify explicit upstream error messages (`Wolvenkit-Resources plugin is not installed…` / `Internal database query failed…`) with no live-scan fallback:

```sh
WK_READER_ACCEPTANCE_VARIANT=missing bash 'artifacts/reader-acceptance/2026-11-27/Start Reader Acceptance.command'
WK_READER_ACCEPTANCE_VARIANT=damaged bash 'artifacts/reader-acceptance/2026-11-27/Start Reader Acceptance.command'
```

For Reload Mods, use `WK_READER_ACCEPTANCE_VARIANT=reload`, open `h:7339834297750940952` from `z_reader_fixture.archive`, click **Rescan**, and verify archive origin updates.

## Projects

1. Open `projects/Reader-A/Reader-A.cpmodproj` via **Open Project…** and confirm `source/scripts/reader-acceptance.reds` automatically migrates to `source/resources/` and empty `scripts/` disappears.
2. Open **Project Settings**, edit metadata, and click **Save**.
3. Open `projects/Reader-B/Reader-B.cpmodproj` and confirm active project and Explorer tree switch cleanly.

[Reader migration technical report](reader-migration-report.md)
