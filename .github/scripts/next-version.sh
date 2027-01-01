#!/usr/bin/env bash
set -eu

config="$(dirname "$0")/../cliff.toml"
cliff() { "${CLIFF:-git-cliff}" --config "$config" "$@"; }

notes="$(cliff --unreleased --strip all)"
if [ -z "$(printf '%s' "$notes" | tr -d '[:space:]')" ]; then
  exit 0
fi

version="$(cliff --bumped-version)"
printf '%s\n' "${version#v}"
