"""Launch the staged app, optionally with the path to an archive."""
import os
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[1]
launcher = ROOT / "artifacts/phase2/macos-arm64/WolvenKit.app/Contents/MacOS/WolvenKit"
if not launcher.is_file():
    raise SystemExit("Build first with python3 scripts/wolvenkit.py build.")
os.execv(str(launcher), [str(launcher), *sys.argv[1:]])
