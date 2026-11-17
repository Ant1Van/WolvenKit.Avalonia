# ADR 0002 · Authenticate disk projections

**Status** — accepted decision. Stage 1 is **ACCEPTED** for the five macOS ARM64/APFS owner
GUI scenarios. [Acceptance and platform scope](../archive-projections.md#stage-1-acceptance-history)

## Context

Disk files can be damaged, swapped or edited with a recomputed public checksum.

## Alternatives

Plain checksum, re-catalogue every source, or HMAC with an independent trusted credential.

## Decision

Treat snapshots as untrusted bytes and authenticate their exact contents using HMAC-SHA256
and the macOS Keychain secret. The binding includes the deployed reader, registered
archive path and source version.
[Snapshot verification](../../../src/WolvenKit.Application/ArchiveProjectionStore.cs#L55) · [Keychain retrieval](../../../src/WolvenKit.Desktop/MacArchiveProjectionKey.cs#L15)

## Rationale

An altered cache blob cannot pass authentication without the separate credential. Two bounded verification passes bind the decoded rows to the authenticated bytes.

## Consequences and limitations

Keychain denial disables restore. Cache-level authentication gives no protection against compromise of the key or the application deployment.
