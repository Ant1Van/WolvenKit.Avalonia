# ADR 0007 · Upstream in-process architecture

**Status** — accepted and deployed. See [Architecture overview](../overview.md).

## Decision

Run upstream WolvenKit's archive, CR2W, Modkit, scripting, and project services directly in-process inside the Avalonia Desktop `GenericHost`. Native Kraken/Oodle (`libwkcodec`) and Wwise audio (`libwwtools`) libraries load in-process via standard P/Invoke.

## Consequences

- Eliminates all out-of-process Worker, IPC, supervisor, and sandbox layers, matching upstream WolvenKit's lifecycle and performance.
- Keeps a clean 7-project solution (`Core`, `RED4`, `Common`, `Modkit`, `App`, `Codec`, `Desktop`) with cross-platform builds across macOS ARM64, Linux, and Windows.
