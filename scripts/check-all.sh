#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

if [[ $# == 1 && $1 == --pure ]]; then
  lane=pure
  solution=DojinshiShopMods.Pure.sln
  workers=2
  unset DOJINSHI_SHIPPING_REFS ShippingRefsDir
elif [[ $# == 2 && $1 == --shipping-refs ]]; then
  lane=full
  solution=DojinshiShopMods.sln
  workers=1
  export DOJINSHI_SHIPPING_REFS="$2"
elif [[ $# == 2 && $1 == --customitems ]]; then
  lane=customitems
  solution=DojinshiShopMods.sln
  workers=1
  export DOJINSHI_SHIPPING_REFS="$2"
  if [[ ! -f "${DOJINSHI_CUSTOMITEMS_DLL:-}" ]]; then
    echo "The CustomItems qualification requires DOJINSHI_CUSTOMITEMS_DLL." >&2
    exit 2
  fi
else
  echo "Usage: $0 --pure | --shipping-refs <absolute-snapshot> | --customitems <absolute-snapshot>" >&2
  exit 2
fi

python3 -B scripts/quality/check-rule-4-8.py --root .
python3 -B scripts/quality/check-public-docs.py --root .
if [[ $solution == DojinshiShopMods.sln ]]; then
  python3 -B scripts/refs/verify-shipping-refs.py "$DOJINSHI_SHIPPING_REFS"
fi
python3 -B scripts/quality/check-analyzer-policy.py
python3 -B scripts/quality/test_policy.py

require_version() {
  local tool="$1" expected="$2" actual
  actual="$("$tool" --version)"
  if [[ $actual != "$expected" ]]; then
    echo "Expected $tool $expected, found $actual" >&2
    exit 2
  fi
}

require_version csharpier 1.1.2
require_version ast-grep "ast-grep 0.51.4"
csharpier check src tests
ast-grep scan -c sgconfig.yml

# The normal cache contains .nupkg files and can also be used as an offline
# folder feed. Set DOJINSHI_NUGET_FEED to keep the writable cache separate.
feed="${DOJINSHI_NUGET_FEED:-$HOME/.nuget/packages}"
dotnet restore "$solution" --locked-mode --configfile NuGet.config --source "$feed" --nologo
dotnet build "$solution" -c Release --no-restore --nologo
if [[ -n ${DOJINSHI_TEST_RESULTS_DIR:-} ]]; then
  mkdir -p -- "$DOJINSHI_TEST_RESULTS_DIR"
  test_results="$(mktemp -d -- "$DOJINSHI_TEST_RESULTS_DIR/run.XXXXXXXXXX")"
  if [[ -n ${GITHUB_OUTPUT:-} ]]; then
    printf 'test-results-dir=%s\n' "$test_results" >> "$GITHUB_OUTPUT"
  fi
else
  test_results="$(mktemp -d)"
  trap 'rm -rf -- "$test_results"' EXIT
fi
if [[ $lane == customitems ]]; then
  for contract in \
    FurnitureRefreshWithOnlyTheLockedProviderNormalizesTheCustomSection \
    FurnitureRefreshWithProviderFirstReusesTheLocalSignature \
    FurnitureRefreshWithZeroDayFirstReusesTheLocalSignature \
    LockedProviderAndShippingFurnitureOverlapMatchTheRegistrationContract \
    ProductSetLookWithLockedProviderSuppressesBareStickerInsideFigureRestorationBracket; do
    dotnet test tests/ZeroDay.IntegrationTests -c Release --no-build --no-restore --nologo \
      --filter "Lane=CustomItemsReal&FullyQualifiedName=DojinshiShop.ZeroDay.IntegrationTests.CustomItemsContractTests.$contract" \
      --logger "trx;LogFileName=$contract.trx" --results-directory "$test_results"
  done
else
  dotnet test "$solution" -c Release --no-build --no-restore --nologo -m:"$workers" \
    --filter 'Lane!=CustomItemsReal' --logger trx --results-directory "$test_results"
fi
python3 -B scripts/quality/receipts/check-test-results.py "$lane" "$test_results"

if [[ $lane == full ]]; then
  if [[ $(uname -s) == Linux ]]; then
    bash tests/ShippingMono.Runner/run.sh "$DOJINSHI_SHIPPING_REFS"
    ./scripts/smoke/test-smoke-gate.sh
  else
    echo "ShippingMono.Runner and Protocol v2 process fixtures are covered by the Linux full CI job."
  fi
  python3 -B scripts/package/test-package.py --shipping-refs "$DOJINSHI_SHIPPING_REFS"
elif [[ $lane == pure ]]; then
  python3 -B scripts/package/test-package.py
fi
echo "ALL CHECKS PASSED."
