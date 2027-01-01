#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 1 || ! $1 =~ ^(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}$ ]]; then
  echo "Usage: $0 X.Y.Z" >&2
  exit 2
fi

props="$(dirname "${BASH_SOURCE[0]}")/../../build/version.props"
python3 -B - "$props" "$1" <<'PY'
from pathlib import Path
import re
import sys

props = Path(sys.argv[1])
version = sys.argv[2]
text = props.read_text(encoding="utf-8")
for name in ("ModsBaseVersion", "ZeroDayVersion", "ZeroDayMinModsBaseVersion", "BundleVersion"):
    text, count = re.subn(rf"<{name}>[^<]*</{name}>", f"<{name}>{version}</{name}>", text)
    if count != 1:
        sys.exit(f"Expected exactly one {name} in {props}.")
props.write_text(text, encoding="utf-8")
PY
