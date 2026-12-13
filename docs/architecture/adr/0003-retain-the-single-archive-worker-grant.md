# ADR 0003 · Retain the single-archive Worker grant

**Status** — superseded for the normal Desktop Reader by [ADR 0007](0007-use-the-upstream-in-process-reader.md). Stage 1 remains historically **ACCEPTED** for the five macOS ARM64/APFS owner
GUI scenarios. [Acceptance and platform scope](../archive-projections.md#stage-1-acceptance-history)

## Context

Every additional file available to a parser expands the authority a compromised reader can use.

## Alternatives

One multi-file grant, mutable grants in one long-lived worker, per-archive Worker pool, or the current boundary.

## Decision

Retain one granted archive per Worker. Switching the archive for a Worker request stops
the previous session before launch. Ready catalogue navigation can use host metadata.
[WorkerClient session switching](../../../src/WolvenKit.Application/WorkerClient.cs#L106)

## Rationale

Lifetime and filesystem permissions stay under the existing platform-specific launcher.
Windows production Worker remains **BLOCKED** and fail-closed.

## Consequences and limitations

Payload access across archives still incurs Worker switching. Stage 1 adds no platform sandbox capability.
