import subprocess
import tempfile
from pathlib import Path

from .log_cases import LOG_WRAPPER, log_cases
from .process_cases import process_cases

ROOT = Path(__file__).resolve().parents[3]


def gate(root):
    yield from log_cases(root)
    yield from process_cases(root)
    result = subprocess.run([LOG_WRAPPER, "legacy.log"], capture_output=True, check=False)
    assert result.returncode == 2
    yield "legacy-usage-rejected"
    result = subprocess.run([ROOT / "scripts/smoke-test.sh"], capture_output=True, check=False)
    assert result.returncode == 2
    yield "unarmed-launcher-rejected"


def main():
    with tempfile.TemporaryDirectory(prefix="dojinshi-smoke-gate-test.") as path:
        cases = list(gate(Path(path)))
    print(f"Smoke gate Protocol v2 tests passed ({len(cases)}/{len(cases)} cases).")


if __name__ == "__main__":
    main()
