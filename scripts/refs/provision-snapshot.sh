#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 3 ]]; then
  echo "Usage: $0 <absolute-managed-dir> <absolute-bepinex-core-dir> <fresh-absolute-snapshot>" >&2
  exit 2
fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
exec python3 -B "$root/verify-shipping-refs.py" --provision-from "$1" "$2" "$3"
