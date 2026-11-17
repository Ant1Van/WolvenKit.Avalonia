"""Run sandbox validation with a fresh, local evidence directory."""
import argparse
import json
import os
from pathlib import Path
import platform
import re
import subprocess
import sys
import time

from dependencies import ROOT

RUNS = ROOT / "evidence/local-runs/phase2.5/execution"


def run(directory, name, *args):
    command = [str(arg) for arg in args]
    env = {**os.environ, "WK_EVIDENCE_DIR": str(directory)}
    replacements = ((str(ROOT.parent), "$WORKSPACE"), (str(Path.home()), "$HOME"))

    def redact(text):
        for prefix, replacement in replacements:
            text = text.replace(prefix, replacement)
        return text

    start = time.monotonic()
    with (directory / f"{name}.txt").open("x", encoding="utf-8") as output:
        process = subprocess.Popen(command, cwd=ROOT, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                   text=True, errors="replace")
        for line in process.stdout:
            output.write(redact(line))
        code = process.wait()
    with (directory / f"{name}.json").open("x", encoding="utf-8") as record:
        json.dump({"argv": [redact(arg) for arg in command], "exit_code": code,
                   "seconds": round(time.monotonic() - start, 3)}, record, indent=2)
    print(f"{name}: exit {code}", flush=True)
    if code:
        raise SystemExit(code)


def baseline(directory):
    run(directory, "source-revision", "git", "rev-parse", "HEAD")
    run(directory, "source-snapshot", "git", "archive", "--format=zip",
        f"--output={directory / 'foundation-source.zip'}", "HEAD")
    for label, script, command in [
        ("before", "phase2.py", "verify"),
        ("regression", "wolvenkit.py", "test"),
        ("after", "phase2.py", "verify"),
    ]:
        step = directory / label
        step.mkdir()
        run(step, f"foundation-{label}", sys.executable, ROOT / "scripts" / script, command)



def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["baseline", "build", "test", "verify"])
    parser.add_argument("--platform", choices=["osx-arm64", "linux-arm64", "win-x64"])
    parser.add_argument("--lane", choices=["isolation", "corpus", "harness"])
    parser.add_argument("--game-root", type=Path)
    parser.add_argument("--run-id", required=True)
    args = parser.parse_args()
    host = {("Darwin", "arm64"): "osx-arm64", ("Linux", "aarch64"): "linux-arm64",
            ("Windows", "AMD64"): "win-x64"}.get((platform.system(), platform.machine()))
    target = args.platform or host
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]{0,79}", args.run_id):
        parser.error("Run ID must contain only letters, digits, underscores or hyphens.")
    if args.game_root is not None and (args.command != "test" or not args.game_root.is_absolute()):
        parser.error("--game-root requires test and an absolute path.")
    if args.command == "baseline" and (target != host or host != "osx-arm64" or args.lane):
        parser.error("The Foundation baseline is only available on macOS ARM64.")
    if args.lane and ((args.command, target, args.lane) not in {
        ("test", "linux-arm64", "isolation"), ("test", "linux-arm64", "corpus"), ("build", "win-x64", "harness")
    }):
        parser.error("Invalid platform and lane combination.")
    directory = RUNS / args.run_id
    if not directory.resolve().is_relative_to((ROOT / "evidence/local-runs").resolve()):
        parser.error("Evidence must stay below evidence/local-runs.")
    try:
        directory.mkdir(parents=True, exist_ok=False)
    except FileExistsError:
        parser.error("Run ID already exists. Choose a fresh ID.")
    print(f"Evidence: {directory.relative_to(ROOT)}", flush=True)
    if args.command == "baseline":
        baseline(directory)
        return
    script = ROOT / f"scripts/phase2_5_{args.command}.py"
    if not script.is_file() or not target:
        raise SystemExit("BLOCKED: this platform command is not available.")
    command = [sys.executable, script, target]
    if args.lane:
        command += ["--lane", args.lane]
    if args.game_root:
        command += ["--game-root", args.game_root]
    run(directory, args.command, *command)


if __name__ == "__main__":
    main()
