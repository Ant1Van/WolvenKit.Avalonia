"""Build, launch and validate the local WolvenKit Avalonia app."""
from pathlib import Path
import os
import subprocess
import sys

from evidence_paths import evidence_directory, new_run_path

ROOT = Path(__file__).resolve().parents[1]


def main(legacy=False):
    commands = {"build": "build.py", "run": "run.py", "test": "test.py", "verify": "verify.py"}
    if len(sys.argv) < 2 or sys.argv[1] not in commands:
        raise SystemExit(f"Usage: python3 scripts/{Path(sys.argv[0]).name} build|run|test|verify [arguments]")
    command, *arguments = sys.argv[1:]
    if not legacy and command == "build":
        arguments.insert(0, "--build-only")
    script = ROOT / "scripts" / commands[command]
    if legacy and command == "verify":
        script = ROOT.parent / "agent-workspace/audits/verify_historical.py"
        if not script.is_file():
            raise SystemExit("BLOCKED: the local historical verifier is absent. Use python3 scripts/wolvenkit.py verify to inspect the current build.")

    os.environ.setdefault("WK_EVIDENCE_DIR", new_run_path())
    print("Evidence:", evidence_directory().relative_to(ROOT), flush=True)
    invocation = [sys.executable, str(script), *arguments]
    if command == "run" or sys.platform != "darwin":
        return subprocess.run(invocation, cwd=ROOT).returncode

    import fcntl

    output = ROOT / "artifacts"
    output.mkdir(exist_ok=True)
    with (output / ".toolchain.lock").open("a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        return subprocess.run(invocation, cwd=ROOT).returncode


if __name__ == "__main__":
    raise SystemExit(main())
