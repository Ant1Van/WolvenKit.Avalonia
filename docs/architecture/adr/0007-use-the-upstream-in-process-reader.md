# ADR 0007 · Upstream in-process Reader

**Status** — approved architecture. macOS ARM64 checkpoint verified. See the [implementation and platform evidence](../reader-in-process.md).

## Decision

Use the Reader architecture in WolvenKit `c6065b22f70cb0a53913f5440d112ab1b7dd00a4`. The Desktop Generic Host owns the original archive and project managers, deferred hash services and document factories. Avalonia uses the pinned source cache and CR2W document lifecycle. Platform adapters handle Avalonia presentation, game installation layouts and native codec loading.

## Consequences

The Desktop parses game archive data and runs its native decoder in-process under the Desktop’s filesystem permissions. The previous one-archive read grant in ADR 0003 applies to historical Worker fixtures. The normal Desktop release build omits the Reader Worker, supervisor and sandbox package. The separate transitional Encoder build retains its own IPC path.

The existing A05 Resources and local snapshot formats remain compatible. Visual tabs requiring WPF or Windows-only graphics libraries stay deferred at the original integration points with owner approval. Windows and Linux runtime evidence remains a platform acceptance requirement.
