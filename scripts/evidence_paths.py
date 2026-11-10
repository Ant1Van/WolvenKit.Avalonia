"""Keep new command output separate from the preserved audit evidence."""
from pathlib import Path
import os
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]


def new_run_path():
    return 'evidence/local-runs/' + time.strftime('%Y%m%dT%H%M%S') + '-' + uuid.uuid4().hex[:8]


def evidence_directory():
    directory = ROOT / os.environ.get('WK_EVIDENCE_DIR', new_run_path())
    directory = directory.resolve()
    if not directory.is_relative_to((ROOT / 'evidence/local-runs').resolve()):
        raise ValueError('Use WK_EVIDENCE_DIR=evidence/local-runs/<new-run>; historical evidence is read-only.')
    directory.mkdir(parents=True, exist_ok=True)
    return directory
