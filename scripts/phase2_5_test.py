"""Run Phase 2.5 managed, native and real sandbox regressions."""
import argparse
import json
import re
import select
import os
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
import time

from build import CORPUS, GAME_DEFAULT, require_host, require_regression_inputs, run
from dependencies import ROOT
from evidence_paths import evidence_directory
from phase2_5_build import PHASE, build_native, require_linux


def process_identity(pid):
    result = subprocess.run(["ps", "-p", str(pid), "-o", "ppid=,lstart=,stat=,command="],
                            capture_output=True, text=True, check=False)
    fields = result.stdout.strip().split(maxsplit=7)
    if result.returncode or len(fields) != 8 or fields[6].startswith("Z"):
        return None
    return fields[0], " ".join(fields[1:6]), fields[6], fields[7]


def same_process(pid, original):
    current = process_identity(pid)
    return current is not None and current[1] == original[1] and current[3] == original[3]


def verify_abrupt_parent(fixture, stop_worker, record):
    with tempfile.TemporaryDirectory(prefix="abrupt-", dir=evidence_directory()) as directory:
        selected = Path(directory).resolve() / "selected.archive"
        selected.write_text("hold", encoding="utf-8")
        read_fd, write_fd = os.pipe()
        os.set_blocking(write_fd, False)
        try:
            host = subprocess.Popen(["dotnet", str(fixture), "--observe-parent", str(selected)],
                                    stdout=subprocess.PIPE, stderr=write_fd, text=True)
        finally:
            os.close(write_fd)
        identities = {}
        try:
            if not select.select([host.stdout], [], [], 10)[0]:
                raise RuntimeError("Timed out waiting for lifecycle fixture readiness.")
            ready = host.stdout.readline().strip()
            match = re.fullmatch(r"READY (\d+) (\d+) (\d+)", ready)
            if not match:
                raise RuntimeError(f"Invalid lifecycle readiness: {ready!r}")
            desktop, supervisor, worker = map(int, match.groups())
            if desktop != host.pid or len({desktop, supervisor, worker}) != 3:
                raise RuntimeError(f"Invalid process ownership: {ready}")
            for pid in (desktop, supervisor, worker):
                identity = process_identity(pid)
                if identity is None:
                    raise RuntimeError(f"Missing process {pid} at readiness.")
                identities[pid] = identity
            if (identities[supervisor][0] != str(desktop) or identities[worker][0] != str(supervisor) or
                    str(selected) not in identities[worker][3]):
                raise RuntimeError(f"Unexpected process tree: {identities}")
            evidence = {pid: observed[:3] for pid, observed in identities.items()}
            print(f"case={'SIGSTOP' if stop_worker else 'hold'} {ready} identities={evidence}", file=record, flush=True)
            if stop_worker:
                os.kill(worker, signal.SIGSTOP)
                deadline = time.monotonic() + 2
                while time.monotonic() < deadline:
                    stopped = process_identity(worker)
                    if stopped and stopped[2].startswith("T"):
                        break
                    time.sleep(0.02)
                else:
                    raise RuntimeError("Worker did not enter the stopped state.")
                print(f"Worker {worker} observed stopped state={stopped[2]}", file=record, flush=True)
            start = time.monotonic()
            host.kill()
            exit_status = host.wait(timeout=5)
            with os.fdopen(os.dup(read_fd), encoding="utf-8") as diagnostics:
                if not select.select([diagnostics], [], [], max(0, 5 - (time.monotonic() - start)))[0]:
                    raise RuntimeError("Supervisor did not report reaping before the deadline.")
                result = diagnostics.readline().strip()
            expected = f"WK_MAC_REAPED supervisor={supervisor} waitpid={worker} status={signal.SIGKILL}"
            print(f"Desktop returncode={exit_status}; {result}", file=record, flush=True)
            if exit_status != -signal.SIGKILL or result != expected:
                raise RuntimeError("Missing confirmation of Worker SIGKILL from waitpid.")
            while time.monotonic() - start < 5:
                if not any(same_process(pid, identities[pid]) for pid in (worker, supervisor)):
                    print(f"PASS: Worker and supervisor gone in {time.monotonic() - start:.3f}s", file=record, flush=True)
                    return
                time.sleep(0.02)
            raise RuntimeError("Worker or supervisor survived the deadline.")
        except Exception as error:
            print(f"FAIL: {error}", file=record, flush=True)
            raise
        finally:
            if host.poll() is None:
                host.kill()
                host.wait(timeout=5)
            host.stdout.close()
            for pid, identity in reversed(list(identities.items())):
                if pid != host.pid and same_process(pid, identity):
                    try:
                        os.kill(pid, signal.SIGKILL)
                    except ProcessLookupError:
                        pass
            os.close(read_fd)


def test_mac(game):
    require_host()
    require_regression_inputs(game)
    output = PHASE / "osx-arm64"
    worker = output / "worker/WolvenKit.Worker.dll"
    fixtures = output / "fixtures"
    if not worker.is_file() or not fixtures.is_dir():
        raise SystemExit("BLOCKED: build the Phase 2.5 macOS bundle first.")
    asan = build_native(output, asan=True)
    run("asan-boundary", "env", "ASAN_OPTIONS=detect_leaks=0", "ctest", "--test-dir", asan, "--output-on-failure")
    run("asan-corpus", "env", "ASAN_OPTIONS=detect_leaks=0", asan / "corpus-tests", CORPUS, game)
    env = ["env", f"WK_TEST_WORKER={worker}", f"WK_TEST_FIXTURES={fixtures}", f"WK_GAME_ROOT={game}"]
    common = ["-c", "Release", "--logger", "console;verbosity=detailed",
              f"-p:WolvenKitMacSupervisor={output / 'app/wk-macos-supervisor'}"]
    run("foundation-managed", *env, "dotnet", "test", "tests/WolvenKit.Tests/WolvenKit.Tests.csproj", *common,
        f"-p:WolvenKitBinaryRoot={output / 'upstream-build'}")
    run("sandbox-managed", *env, "dotnet", "test", "tests/WolvenKit.Sandbox.Tests/WolvenKit.Sandbox.Tests.csproj", *common)
    with (evidence_directory() / "abrupt-parent.txt").open("x", encoding="utf-8") as record:
        for stop_worker in (False, True):
            verify_abrupt_parent(fixtures / "lifecycle/SandboxLifecycleProbe.dll", stop_worker, record)
    print("PASS: macOS supervisor reaped both the held and stopped Worker after Desktop SIGKILL.")


def verify_linux_abrupt_parent(harness):
    with tempfile.TemporaryDirectory(prefix="abrupt-", dir=evidence_directory()) as directory:
        selected = Path(directory) / "selected.archive"
        selected.write_text("hold", encoding="utf-8")
        probe = subprocess.run(["dotnet", str(harness), "--abrupt-parent", str(selected)],
                               capture_output=True, text=True, timeout=15, check=True)
        identities = [(process["Pid"], process["Start"]) for process in json.loads(probe.stdout)]

        def running(pid, identity):
            try:
                text = Path(f"/proc/{pid}/stat").read_text()
            except FileNotFoundError:
                return False
            fields = text[text.rindex(")") + 2:].split()
            return fields[0] != "Z" and fields[19] == identity

        for _ in range(30):
            if not any(running(*process) for process in identities):
                print("PASS: no Linux worker, namespace init or supervisor survived abrupt host exit.")
                return
            time.sleep(0.1)
        raise SystemExit("FAIL: a Linux sandbox process survived abrupt host exit.")


def test_linux(lane, game):
    require_linux()
    output = PHASE / "linux-arm64"
    harness = output / "harness/LinuxSandboxHarness.dll"
    if not harness.is_file():
        raise SystemExit("BLOCKED: build the Linux ARM64 sandbox harness first.")
    if lane == "isolation":
        run("linux-isolation", "dotnet", harness)
        verify_linux_abrupt_parent(harness)
        return
    worker = output / "worker/WolvenKit.Worker.dll"
    asan = output / "build/native-asan"
    if not all(path.is_file() for path in (worker, asan / "corpus-tests", CORPUS,
               game / "content/basegame_2_mainmenu.archive", game / "ep1/lang_en_text.archive")):
        raise SystemExit("BLOCKED: missing Linux build outputs, corpus manifest or approved archives.")
    run("linux-asan-boundary", "env", "ASAN_OPTIONS=detect_leaks=1", "ctest", "--test-dir", asan, "--output-on-failure")
    run("linux-asan-corpus", "env", "ASAN_OPTIONS=detect_leaks=1", asan / "corpus-tests", CORPUS, game)
    run("linux-core-red4", "dotnet", harness, "--worker", worker, game)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform")
    parser.add_argument("--lane", choices=["isolation", "corpus"])
    parser.add_argument("--game-root", type=Path, default=Path(os.environ.get("WK_GAME_ROOT", GAME_DEFAULT)))
    args = parser.parse_args()
    game = args.game_root.expanduser().resolve()
    if args.platform == "osx-arm64" and not args.lane:
        test_mac(game)
    elif args.platform == "linux-arm64" and args.lane:
        test_linux(args.lane, game)
    else:
        raise SystemExit("BLOCKED: the selected Phase 2.5 test lane is unavailable.")


if __name__ == "__main__":
    main()
