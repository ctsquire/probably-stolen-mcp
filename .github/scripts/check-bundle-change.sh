#!/usr/bin/env bash
# Fails when a change set touches the shipped bridge DLL without touching the bridge source it is
# built from. The DLL runs inside players' games, so a binary-only change must not slip through
# review. Usage: check-bundle-change.sh <base ref> (for example origin/main).
set -euo pipefail

base="${1:?usage: check-bundle-change.sh <base ref>}"
changed="$(git diff --name-only "$base"...HEAD)"

if grep -qx 'bridge/ProbablyStolenMcpBridge.dll' <<<"$changed"; then
  if ! grep -Eq '^game-bridge/([^/]+\.cs|manifest\.xml)$' <<<"$changed"; then
    echo "::error file=bridge/ProbablyStolenMcpBridge.dll::The bridge DLL changed but no bridge source (game-bridge/*.cs or manifest.xml) did. Rebuild it from source with npm run bundle-bridge and commit both."
    exit 1
  fi
  echo "The bridge DLL changed together with its source."
else
  echo "The bridge DLL is unchanged."
fi
