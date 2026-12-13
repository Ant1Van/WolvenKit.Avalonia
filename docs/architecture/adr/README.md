# Architecture decision records

The five decisions below were accepted during Stage 1 design. Their implementation
subsequently passed physical owner GUI acceptance in the macOS ARM64/APFS scope.
Platform limits and the evidence for that scope are recorded in the
[Stage 1 acceptance history](../archive-projections.md#stage-1-acceptance-history).

- [0001 · Long-lived metadata catalogue](0001-long-lived-metadata-catalogue.md)
- [0002 · Authenticate disk projections](0002-authenticate-disk-projections.md)
- [0003 · Retain the single-archive Worker grant](0003-retain-the-single-archive-worker-grant.md)
- [0004 · Validate native source identity](0004-validate-native-source-identity.md)
- [0005 · Separate catalogue and payload operations](0005-separate-catalogue-and-payload-operations.md)

[0006 · Versioned SQLite relationships with live archive fallback](0006-versioned-relationship-snapshots.md)
records A05 Resources Parity acceptance on macOS ARM64/APFS.

[0007 · Upstream in-process Reader](0007-use-the-upstream-in-process-reader.md) records the current Desktop boundary.
