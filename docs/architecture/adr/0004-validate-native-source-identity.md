# ADR 0004 · Validate native source identity

**Status** — accepted decision. Stage 1 is **ACCEPTED** for the five macOS ARM64/APFS owner
GUI scenarios. [Acceptance and platform scope](../archive-projections.md#stage-1-acceptance-history)

## Context

An unchanged pathname and length can refer to replaced or edited content.

## Alternatives

Path and modified time, full archive digest on every startup, or a native local file version.

## Decision

Use the macOS ARM64 APFS device, inode, length, mtime and ctime contract with a retained
handle and pathname checks. [Native file identity](../../../src/WolvenKit.Application/ArchiveFileVersion.cs#L12) · [Version and generation check](../../../src/WolvenKit.Application/ArchiveWorkspace.Catalog.cs#L112)

## Rationale

The native identity detects ordinary replacement and writes without reading gigabytes of game payload. Generation checks stop stale publication.

## Consequences and limitations

Unsupported filesystems and platforms use the existing Worker path and its failure
handling. Windows/Linux disk cache is disabled and **NOT TESTED**. Native file identity
detects ordinary edits and replacement. It provides no cryptographic proof of source content.
