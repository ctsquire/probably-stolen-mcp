#!/usr/bin/env bash
# Prints the CHANGELOG.md section for one version (the lines under "## <version>" up to the next
# "## " heading). Prints nothing when there is no such section. Usage: release-notes.sh 0.13.0
set -euo pipefail

version="${1:?usage: release-notes.sh <version>}"
awk -v version="$version" '
  $0 ~ "^## " { if (found) exit; if ($2 == version) { found = 1; next } }
  found { print }
' "${CHANGELOG:-CHANGELOG.md}"
