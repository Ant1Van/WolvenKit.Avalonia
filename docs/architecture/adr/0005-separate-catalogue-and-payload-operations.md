# ADR 0005 · Separate catalogue and payload operations

**Status** — accepted decision. Stage 1 is **ACCEPTED** for the five macOS ARM64/APFS owner
GUI scenarios. [Acceptance and platform scope](../archive-projections.md#stage-1-acceptance-history)

## Context

An indexed resource can have an unreadable payload, and a metadata snapshot cannot authorize an open.

## Alternatives

Decode during catalogue construction, use restored rows as direct authority, or verify through Worker when opening.

## Decision

Catalogue structure and bounded classification separately. Open new Inspector documents
through the existing sandbox Worker and compare the returned normalized depot name for
restored rows. A03 may reuse a previously verified document snapshot.
[Bounded type classification](../../../src/WolvenKit.Adapters/ArchiveSession.cs#L105) · [Inspector open and identity check](../../../src/WolvenKit.Application/ArchiveWorkspace.cs#L251)

## Rationale

Browsing does not require full CR2W document reads. Bounded type probes can read resource
prefixes when needed. Existing reader and decompression guards, A03 snapshots and source
precedence still apply.

## Consequences and limitations

Catalogue success covers metadata only. Future extraction and A08 need an equivalent live Worker check.

Stage 2 keeps the same boundary and separates dictionary preparation inside the Worker.
Catalogue requests prepare depot names and missing extensions. A05 prepares depot names
and NodeRef aliases before the bounded scan. Inspector keeps full preparation before reading.
Stage 2 is **ACCEPTED** in the verified macOS ARM64/APFS scope. Eager Inspector preparation and open performance issues remain documented.
[Stage 2 Worker contract](../hash-service-performance.md#worker-contract) · [Stage 3 scheduling contract](../worker-scheduling.md#stage-3-scheduling-contract)


Stage 3 applies the same separation to admission. Ready catalogue reads use a
published snapshot without reserving the Worker. Cold reads and new documents
share the existing Workspace and WorkerClient gates. Keep one grant and preserve
the open-document pause after the Checkpoint 4 NO-GO. Stage 3 Checkpoints 1–3 are accepted on macOS ARM64/APFS.
