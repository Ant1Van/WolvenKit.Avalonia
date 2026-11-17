# macOS ARM64 encoder IPC v1

Original RED4 writers call synchronous Core compression. On macOS the pinned
Core invokes a native import directly and interprets a zero result as a valid
stored input. An IPC failure must therefore throw into the write operation.
The macOS Desktop build adds an optional synchronous encoder endpoint to a
local Core export. A scoped adapter supplies the operation's cancellation token
to the asynchronous IPC client and waits only on the background writing thread.
Writer serialization and the read Worker's original Core are preserved.

Every IPC call starts one sandboxed encoder, with no archive or destination
path in the request. The 4 MiB limit applies to an individual compression call.
Writers keep their original segment boundaries. A bigger individual call fails
explicitly. Destination publication uses a same-directory temporary file and
one rename after the writer succeeds.

## Local macOS bundle

Run from the Avalonia checkout:

```sh
python3 scripts/build_encoder_ipc.py
app=artifacts/phase3/osx-arm64/WolvenKit.app/Contents/MacOS/WolvenKit
"$app" --kraken-encode input.bin output.kraken
"$app" --kraken-rewrite-cr2w input.env output.env
"$app" --kraken-build-archive extracted-resources scratch.archive
```

The bundled launcher exposes these as command-line operations. The GUI archive
reader remains a separate session. Ctrl+C cancels the current command. The
encoder supervisor closes its lifetime pipe, kills the child if still running
and waits for confirmed reaping before the command finishes.

Build a separate validation bundle with `python3 scripts/build_encoder_ipc.py --validation`.
Run both bundles through `python3 scripts/verify_encoder_ipc.py <archive> <extracted-cr2w-dir> <new-scratch-dir>`.
The validation switch enables only the in-app regression entry point.
