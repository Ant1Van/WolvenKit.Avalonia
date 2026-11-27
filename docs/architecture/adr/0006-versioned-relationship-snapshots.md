# ADR 0006 · Versioned SQLite relationships with live archive fallback

**Status** — A05 Resources Parity **ACCEPTED** on macOS ARM64/APFS in the
verified scope. The owner confirmed 8/8 physical GUI scenarios on
27 November 2026. A05 runtime on Windows and Linux remains **NOT TESTED**.

## Context

Pinned WPF queries a published relationship database. The database lacks game
archive file versions and mod coverage. Live Worker scanning is useful within
its explicit limits and can be slow for reverse lookups across archives.

## Decision

Use the authenticated official Resources product for the primary Find Uses
and Find Using results in Asset Browser and Inspector. Find Uses selects
the outgoing source by archive, source kind and hash. Find Using selects
distinct incoming owner hashes through the reverse index. Both resolve
against the connected catalogue using the pinned upstream fresh-load order.
The winning row retains its archive identity. A successful empty reply
completes the query.

An unavailable or rejected Resources product permits the existing local
snapshot and bounded live fallback. Retry live explicitly invokes the
bounded Worker route. Text operators retain their existing scope and
historical suggestions. Exact local relationships still require verified
source versions. The catalogue and Worker enforce the existing payload
access checks.

## Alternatives and consequences

Directly opening the upstream database relies on an unverified journal and
file version. Always scanning live repeats work and hits existing scan bounds.
Giving an archive Worker an extra database grant would change its security
model. The chosen design preserves archive isolation and current resource
identity. Preparation needs staged disk space. Cold catalogue matching can
start Workers for metadata, and exact local evidence depends on source
coverage. [Relationship contract and validation](../relationship-snapshots.md)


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
coverage. The local reverse path reuses confirmed edges, and Retry live forces
the bounded recheck. Published hash matches identify catalogue rows. They
carry no claim that another origin or file version has the same exact local
edge.

## Open work

Windows and Linux A05 runtime validation, WPF Reload Mods slot reuse,
the existing Inspector regression and cold-catalogue diagnostic failures,
and full-installation search performance without prepared catalogues remain
open. [Acceptance record and backlog](../relationship-snapshots.md#open-backlog)
