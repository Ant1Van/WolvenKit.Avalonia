"""Export and patch the two local pins into a new research directory."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile


HERE = Path(__file__).resolve().parent
PINS = {
    "kraken": "f75df7ab817d9ffb43ea8ad84a698ad3df9ba4c1",
    "simde": "e9cc73da14ab6bc2bf7c2bb4f1c2645415515d8b",
}
PATCHES = (
    (HERE / "patches/compr_match_finder.diff",
     "689bebb34dda6d25056812da6371633f0bff1635083cf4fdac303a897e802764"),
    (HERE / "patches/return-error.diff", "f6501926f513c79fe64b135fcf6bec77074f3a564248755d9338534025b745ca"),
)

POSTIMAGES = {
    "compr_match_finder.cpp": "61b21d0c3a4ef8525ef9791225c9df50c77b108ca982ebe5a25787e688615407",
    "kraken.cpp": "ecabd0ef0ef9b05b4b6b9f716b2d760b5368d16966780ebf0bff752ba7fdd063",
}


def git(repo, *args):
    return subprocess.check_output(["git", "-C", str(repo), *args])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("kraken", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if sys.platform != "darwin":
        parser.error("This preparation is for the macOS research build.")
    kraken = args.kraken.resolve()
    output = args.output.resolve()
    if output.exists() or output.is_relative_to(kraken):
        parser.error("Output must be new and outside the upstream checkout.")
    repos = {"kraken": kraken, "simde": kraken / "simde"}
    for name, repo in repos.items():
        if git(repo, "rev-parse", "HEAD").decode().strip() != PINS[name]:
            parser.error(f"Unexpected {name} HEAD.")
    if git(kraken, "rev-parse", "HEAD:simde").decode().strip() != PINS["simde"]:
        parser.error("Unexpected SIMDe gitlink.")
    patches = {}
    for path, digest in PATCHES:
        patch = path.read_bytes()
        if hashlib.sha256(patch).hexdigest() != digest:
            parser.error(f"Unexpected SHA-256 for {path.name}.")
        patches[path.name] = patch

    with tempfile.TemporaryDirectory(dir=output.parent) as temporary:
        source = Path(temporary) / "source"
        source.mkdir()
        for name, repo in repos.items():
            target = source if name == "kraken" else source / "simde"
            target.mkdir(exist_ok=True)
            subprocess.run(["tar", "-xf", "-", "-C", str(target)],
                           input=git(repo, "archive", PINS[name]), check=True)
        # git apply permits offset search. Compare postimages with the vetted blobs.
        for patch in patches.values():
            subprocess.run(["git", "apply", "-p1", "-"], cwd=source, input=patch, check=True)
        for name, digest in POSTIMAGES.items():
            if hashlib.sha256((source / name).read_bytes()).hexdigest() != digest:
                parser.error(f"Unexpected patched content for {name}.")
        manifest = {"pins": PINS,
                    "patches": {path.name: digest for path, digest in PATCHES},
                    "postimages": POSTIMAGES}
        (source / "research-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
        source.rename(output)


if __name__ == "__main__":
    main()
