# ADR 0006 · Versioned SQLite relationships with live archive fallback

**Status** — implemented in the macOS candidate, with manual acceptance pending.
Integrated KARK decoding and incremental local coverage are implemented. Other platform authenticated storage runtime remains open.

## Context

Pinned WPF queries a published relationship database. The database lacks game
archive file versions and mod coverage. Live Worker scanning is useful within
its explicit limits and can be slow for reverse lookups across archives.

## Decision

Keep one A05 path in ArchiveWorkspace. Use authenticated SQLite for exact
relationships, with live Worker fallback. Present official rows without
current archive-version evidence as historical suggestions. Keep upstream
relationship tables and add a reverse index and explicit coverage records.
No relationship row authorizes a payload grant.

## Alternatives and consequences

Directly opening the upstream database relies on an unverified journal and
file version. Always scanning live repeats work and hits existing scan bounds.
Giving an archive Worker an extra database grant would change its security
model. The chosen design preserves archive isolation and current resource
identity. Preparation needs staged disk space. Exact acceleration depends on
source coverage. [Relationship contract and validation](../relationship-snapshots.md)


## Completion amendment

The existing guarded decoder has a Resources-specific entry with fixed release
bounds and file-backed input/output. General resource limits stay unchanged.
The single archive Worker supplies bounded relationship batches. An enumerated
partial snapshot avoids recurring broad scans, keeps Partial and offers Retry
live explicitly. Incremental preparation compares exact source versions and
publishes each completed source independently. A prior authenticated product
can be restored. [Completion validation](../relationship-snapshots.md#a05-completion-validation)


The official Resources decoder admits only the pinned 2.3.0 body and raw size
following digest verification. File mappings and guarded native buffers avoid
large managed arrays. Its observed memory and cancellation boundaries are in
the linked validation. A future release requires deliberate revalidation of
this profile. Partial or recovered live reads stay incomplete in persistent
coverage. Ordinary reverse queries reuse their confirmed edges, and an explicit
Retry live forces the bounded recheck. This avoids automatically repeating the
same omitted parses on every UI request. Hash equality alone cannot transfer
an edge to a different origin or source version.
