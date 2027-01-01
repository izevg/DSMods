#!/usr/bin/env bash
set -euo pipefail

refs="$1"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
runner="$root/tests/ShippingMono.Runner"
runtime="$root/src/ModsBase/Runtime/bin/Release/netstandard2.1/DojinshiShop.ModsBase.Runtime.dll"
sdk_version="$(dotnet --version)"
sdk_base="$(dotnet --list-sdks | awk -v version="$sdk_version" '$1 == version {gsub(/[][]/, "", $2); print $2}')"
mono_lib="${DOJINSHI_MONO_FRAMEWORK:-/usr/lib/mono/4.5}"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT

export MONO_PATH="$mono_lib:$refs/BepInEx/core:$refs/Managed"
unset MONO_ENV_OPTIONS
mono --version | sed -n '1p'

dotnet "$sdk_base/$sdk_version/Roslyn/bincore/csc.dll" \
  -nologo -noconfig -nostdlib+ -langversion:12 -warnaserror+ -platform:x64 \
  -r:"$mono_lib/mscorlib.dll" -r:"$mono_lib/System.dll" -r:"$mono_lib/System.Core.dll" \
  -r:"$refs/Managed/netstandard.dll" -r:"$refs/Managed/Hshop.Game.Cleaning.dll" \
  -r:"$refs/Managed/Hshop.Game.dll" -r:"$refs/Managed/Hshop.UI.ViewModels.dll" \
  -r:"$refs/Managed/UnityEngine.CoreModule.dll" \
  -r:"$refs/BepInEx/core/0Harmony.dll" -r:"$refs/BepInEx/core/BepInEx.dll" \
  -r:"$refs/BepInEx/core/BepInEx.Preloader.dll" -r:"$refs/BepInEx/core/Mono.Cecil.dll" \
  -r:"$runtime" -out:"$work/ShippingMono.Runner.exe" \
  "$runner/"*.cs "$runner/Cases/"*.cs "$runner/Cases/ZeroDay/"*.cs

setup_case() {
  local name="$1" fake="$2"
  local base="$fake/BepInEx/plugins/nested/Base" zero="$fake/BepInEx/plugins/nested/ZeroDay"
  mkdir -p "$base" "$zero" "$fake/BepInEx/core" "$fake/BepInEx/patchers"
  cp "$runtime" "$base/"
  cp "$root/src/ModsBase/Domain/bin/Release/netstandard2.1/DojinshiShop.ModsBase.Domain.dll" "$base/"
  cp "$root/src/Mods/ZeroDay/Plugin/bin/Release/netstandard2.1/DojinshiShop.ZeroDay.dll" "$zero/"
  cp "$root/src/Mods/ZeroDay/Domain/bin/Release/netstandard2.1/DojinshiShop.ZeroDay.Domain.dll" "$zero/"
  case "$name" in
    loader-base-only|loader-missing-zero) rm -f -- "$zero/"*.dll ;;
    loader-missing-base) rm -f -- "$base/DojinshiShop.ModsBase.Runtime.dll" ;;
    loader-missing-base-domain) rm -f -- "$base/DojinshiShop.ModsBase.Domain.dll" ;;
    loader-missing-zero-domain) rm -f -- "$zero/DojinshiShop.ZeroDay.Domain.dll" ;;
    loader-duplicate)
      mkdir "$fake/BepInEx/plugins/backup"
      cp "$base/DojinshiShop.ModsBase.Domain.dll" "$fake/BepInEx/plugins/backup/Renamed.dll"
      ;;
    loader-stale-preload) cp "$base/DojinshiShop.ModsBase.Domain.dll" "$fake/" ;;
    loader-linked-subdirectory) ln -s "$base" "$fake/BepInEx/plugins/linked" ;;
    loader-linked-domain)
      mv "$base/DojinshiShop.ModsBase.Domain.dll" "$fake/"
      ln -s "$fake/DojinshiShop.ModsBase.Domain.dll" "$base/DojinshiShop.ModsBase.Domain.dll"
      ;;
  esac
}

mono_jit_receipt() {
  # Standalone Mono prints this boilerplate when JIT-compiling calls into the absent Unity player.
  # Check the process exit separately and retain every other output line for the receipt check.
  awk '
    /^cant resolve internal call to "Unity(Engine|\.Profiling)\..*" \(tested without signature also\)$/ { next }
    /^The out of sync library is: .*\/UnityEngine\.[[:alnum:]_.]+\.dll$/ { next }
    $0 == "Your mono runtime and class libraries are out of sync." { next }
    $0 == "When you update one from git you need to update, compile and install" { next }
    $0 == "the other too." { next }
    /^Do not report this as a bug unless you.re sure you have updated correctly:$/ { next }
    $0 == "you probably have a broken mono install." { next }
    $0 == "If you see other errors or faults after this message they are probably related" { next }
    $0 == "and you need to fix your mono install first." { next }
    NF { print }
  '
}

cases=(
  patch-local-first patch-foreign-first patch-transpiler-fault patch-uncertain-owner
  patch-zero-day-modules
  loader-base-only loader-base-first loader-zero-first
  loader-missing-base loader-missing-zero loader-missing-base-domain loader-missing-zero-domain
  loader-duplicate loader-mixed loader-stale-preload
  loader-linked-parent loader-linked-subdirectory loader-linked-domain
  host-incompatible-sdk host-base-first host-failed-activation host-owner-quarantine host-duplicate-owner
  probe-protocol-prefix
)
for name in "${cases[@]}"; do
  fake="$work/$name"
  if [[ "$name" == loader-linked-parent ]]; then
    setup_case "$name" "$fake-physical"
    ln -s "$fake-physical" "$fake"
  else
    setup_case "$name" "$fake"
  fi
  case_mono_path="$MONO_PATH"
  if [[ "$name" == patch-zero-day-modules ]]; then
    preparation="$(cd "$work" && timeout 30s mono ShippingMono.Runner.exe prepare-mono-fixture "$refs" "$fake")"
    if [[ "$preparation" != "MONO_PASS prepare-mono-fixture" ]]; then
      echo "Unexpected Unity-free Mono fixture receipt: $preparation" >&2
      exit 1
    fi
    case_mono_path="$fake:$case_mono_path"
  fi
  if ! receipt="$(cd "$work" && MONO_PATH="$case_mono_path" timeout 30s mono ShippingMono.Runner.exe "$name" "$refs" "$fake")"; then
    echo "Mono failed for $name: $receipt" >&2
    exit 1
  fi
  if [[ "$name" == patch-zero-day-modules ]]; then
    receipt="$(mono_jit_receipt <<< "$receipt")"
  fi
  if [[ "$receipt" != "MONO_PASS $name" ]]; then
    echo "Unexpected Unity-free Mono receipt for $name: $receipt" >&2
    exit 1
  fi
  echo "$receipt"
done
echo "ShippingMono.Runner passed (${#cases[@]}/${#cases[@]} cases)."
