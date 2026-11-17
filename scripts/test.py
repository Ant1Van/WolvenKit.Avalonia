"""Run managed, native ASan and real archive regression on macOS ARM64."""
import argparse
import os
from pathlib import Path
import sys

from build import ARTIFACTS, GAME_DEFAULT, MAC_OUTPUT, ROOT, native_regression, require_host, require_regression_inputs, run


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-root", type=Path, default=Path(os.environ.get("WK_GAME_ROOT", GAME_DEFAULT)))
    args = parser.parse_args()
    game = args.game_root.expanduser().resolve()

    require_host()
    require_regression_inputs(game)
    worker = ARTIFACTS / "worker/WolvenKit.Worker.dll"
    fixtures = ARTIFACTS / "fixtures"
    if not worker.is_file() or not fixtures.is_dir():
        raise SystemExit("BLOCKED: build first with python3 scripts/wolvenkit.py build.")

    native_regression(game)
    run("managed-final-tests", "env", f"WK_TEST_WORKER={worker}", f"WK_TEST_FIXTURES={fixtures}",
        f"WK_GAME_ROOT={game}", "dotnet", "test", "tests/WolvenKit.Tests/WolvenKit.Tests.csproj",
        f"-p:WolvenKitMacSupervisor={MAC_OUTPUT / 'app/wk-macos-supervisor'}",
        "-c", "Release", "--logger", "console;verbosity=normal")
    run("current-output-check", sys.executable, ROOT / "scripts/verify.py")


if __name__ == "__main__":
    main()
