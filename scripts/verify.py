"""Inspect the currently staged macOS app and worker."""
import hashlib
import json
from pathlib import Path
import subprocess

from evidence_paths import evidence_directory

ROOT = Path(__file__).resolve().parents[1]


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def require(condition, message):
    if not condition:
        raise ValueError(message)


def verify(evidence):
    lines = []
    forbidden = ('sharpdx', 'directxtex', 'helixtoolkit', 'naudio', 'syncfusion', 'avalonia.win32', 'avalonia.x11', 'presentationframework', 'windowsdesktop', 'nativeassets.win32')
    for directory in [ROOT / 'artifacts/phase2/macos-arm64/app']:
        packages = set()
        for path in directory.glob('*.deps.json'):
            packages.update(json.loads(path.read_text())['libraries'])
        require(packages, f'No dependency manifests: {directory}')
        rejected = [p for p in packages if any(name in p.lower() for name in forbidden)]
        require(not rejected, f'Windows/unneeded dependencies: {rejected}')
        lines.append(f'PASS dependency graph {directory.relative_to(ROOT)} libraries={len(packages)} no forbidden Windows/UI dependencies')
        (evidence / f'{directory.name}-libraries.json').write_text(json.dumps(sorted(packages), indent=2) + '\n')

    app = ROOT / 'artifacts/phase2/macos-arm64/app'
    require(not any(p.suffix == '.exe' or any(part.startswith(('win-', 'linux-')) for part in p.relative_to(app).parts) for p in app.rglob('*') if p.is_file()), "Unexpected foreign runtime files in the app.")
    host_info = subprocess.check_output(['file', str(app / 'WolvenKit.Desktop')], text=True)
    require("arm64" in host_info and "x86_64" not in host_info, "The apphost is not ARM64-only.")
    lines.append('PASS native application host ' + host_info.strip())
    lines.append('PASS final app contains no Windows/Linux runtime assets')
    binary = ROOT / 'artifacts/build/native/libwkcodec.dylib'
    wwtools_binary = ROOT / 'artifacts/build/native/libwwtools.dylib'
    staged = ROOT / 'artifacts/phase2/macos-arm64/WolvenKit.app/Contents/MacOS'
    codec_path = 'native/osx-arm64/libwkcodec.dylib'
    for copy in [app / codec_path, staged / codec_path]:
        require(sha256(copy) == sha256(binary), 'Staged codec differs from the tested binary')
    for copy in [app / 'libwwtools.dylib', staged / 'libwwtools.dylib']:
        require(sha256(copy) == sha256(wwtools_binary), 'Staged wwtools differs from the tested binary')
    require(sha256(staged / "WolvenKit.Desktop") == sha256(app / "WolvenKit.Desktop"), "The staged apphost differs from the build.")
    require(sha256(staged / "WolvenKit.Desktop.dll") == sha256(app / "WolvenKit.Desktop.dll"),
            "The staged Desktop assembly differs from the build.")
    for deployment in (app, staged):
        require(not (deployment / "worker").exists()
                and not (deployment / "wk-macos-supervisor").exists()
                and not (deployment / "WolvenKit.Sandbox.dll").exists(),
                "Reader Worker or sandbox components are present in the Desktop deployment.")
    require('exec "$here/WolvenKit.Desktop"' in (staged / "WolvenKit").read_text(), "The launcher does not invoke the staged apphost.")
    lines.append('PASS app bundle contains the tested host, Desktop, codec, and wwtools bytes')
    for command in [['file', str(binary)], ['lipo', '-archs', str(binary)], ['nm', '-gU', str(binary)], ['otool', '-L', str(binary)]]:
        output = subprocess.check_output(command, text=True)
        if command[0] in ('file', 'lipo'):
            require("arm64" in output and "x86_64" not in output, "The native codec is not ARM64-only.")
        if command[0] == 'nm':
            symbols = {line.split()[-1] for line in output.splitlines() if line.split()}
            require(symbols == {
                "_Kraken_Compress",
                "_Kraken_Decompress",
                "_WK_LiveAllocationBytes",
                "_WK_LastError",
                "_WK_ResourcesDecompress",
            },
                    f"Unexpected codec exports: {sorted(symbols)}")
        lines.append('$ ' + ' '.join(command) + '\n' + output.rstrip())
    lines.append(f'PASS native binary SHA256={sha256(binary)}')
    for command in [['file', str(wwtools_binary)], ['lipo', '-archs', str(wwtools_binary)], ['nm', '-gU', str(wwtools_binary)], ['otool', '-L', str(wwtools_binary)]]:
        output = subprocess.check_output(command, text=True)
        if command[0] in ('file', 'lipo'):
            require("arm64" in output and "x86_64" not in output, "The native wwtools library is not ARM64-only.")
        if command[0] == 'nm':
            symbols = {line.split()[-1] for line in output.splitlines() if line.split()}
            require(symbols == {"_get_wem_to_ogg_size", "_wem_to_ogg"},
                    f"Unexpected wwtools exports: {sorted(symbols)}")
        lines.append('$ ' + ' '.join(command) + '\n' + output.rstrip())
    lines.append(f'PASS native wwtools SHA256={sha256(wwtools_binary)}')
    return "\n".join(lines) + "\nEXIT CODE: 0\n"


if __name__ == "__main__":
    evidence = evidence_directory()
    log = evidence / "output-verification.log"
    if log.exists():
        raise SystemExit("Refusing to overwrite an existing verification log.")
    try:
        result = verify(evidence)
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        result = f"FAIL {type(error).__name__}: {error}\nEXIT CODE: 1\n"
        code = 1
    else:
        code = 0
    result = result.replace(str(ROOT.parent), "$WORKSPACE").replace(str(Path.home()), "$HOME")
    log.write_text(result, encoding="utf-8")
    print(result)
    raise SystemExit(code)
