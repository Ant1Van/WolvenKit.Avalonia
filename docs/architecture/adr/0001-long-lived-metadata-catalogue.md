# ADR 0001 · Long-lived metadata catalogue

**Status** — accepted decision. Stage 1 is **ACCEPTED** for the five macOS ARM64/APFS owner
GUI scenarios. [Acceptance and platform scope](../archive-projections.md#stage-1-acceptance-history)

## Context

Archive switching requires a fresh sandbox Worker. Repeated navigation benefits from the long-lived upstream catalogue.

## Alternatives

A Worker with multiple active archives, a Worker pool, or the existing application catalogue.

## Decision

Use ArchiveWorkspace and CatalogIndex for metadata and search. Rehydrate the same index
on demand from one snapshot per registered archive path and version.
[Workspace projection acquisition](../../../src/WolvenKit.Application/ArchiveWorkspace.Catalog.cs#L89) · [CatalogIndex](../../../src/WolvenKit.Contracts/CatalogIndex.cs#L4)

## Rationale

Metadata queries use compact projected rows; reuse preserves filters and precedence without more native processes.

## Consequences and limitations

The application owns a bounded metadata cache and must invalidate it on version and generation changes.
