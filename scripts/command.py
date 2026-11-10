"""Run a build or test command and capture its exit status in the current run."""
import os
from pathlib import Path
import shlex
import subprocess
import sys
import time

from evidence_paths import evidence_directory

ROOT = Path(__file__).resolve().parents[1]
WORKSPACE = ROOT.parent
name, *command = sys.argv[1:]
start = time.monotonic()
log = evidence_directory() / f"{name}.log"
if log.exists():
    raise SystemExit("Refusing to overwrite an existing command log. Select a new run directory.")
env = {
    **os.environ,
    "NUGET_PACKAGES": os.environ.get("NUGET_PACKAGES", str(WORKSPACE / "packages")),
    "NUGET_HTTP_CACHE_PATH": os.environ.get("NUGET_HTTP_CACHE_PATH", str(ROOT / ".http-cache")),
    "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
    "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE": "true",
}
result = subprocess.run(command, cwd=ROOT, env=env, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
summary = f"$ {shlex.join(command)}\n{result.stdout}\nEXIT CODE: {result.returncode}\nSECONDS: {time.monotonic() - start:.2f}\n"
summary = summary.replace(str(WORKSPACE), "$WORKSPACE").replace(str(Path.home()), "$HOME")
log.write_text(summary, encoding="utf-8")
print(summary[-9000:])
sys.exit(result.returncode)
