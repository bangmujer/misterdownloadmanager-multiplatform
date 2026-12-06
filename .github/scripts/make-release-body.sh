#!/usr/bin/env bash
# make-release-body.sh — build the standardized MDM multiplatform release body.
#
# Usage:
#   make-release-body.sh <tag> <version> <prev_tag|-> <prerelease true|false>
#
#   tag         Release tag: v0.2.0 (versioned) or latest (rolling).
#   version     Version from the VERSION file, e.g. 0.4.0.
#   prev_tag    Previous version tag (v0.1.1) or "-" when there is none.
#   prerelease  true or false (true when the version contains a hyphen).
#
# Body sources, in order:
#   1. CHANGELOG.md in the repo root — the "## <version>" section; its
#      "### Added" / "### Changed" / "### Fixed" bullets become
#      What's New / Improvements / Bug Fixes.
#   2. GitHub-generated notes (pull requests, via `gh api ... generate-notes`,
#      categorized by .github/release.yml) — included as "Changes from pull
#      requests" when non-empty. Skipped when `gh` is unavailable or
#      returns nothing (e.g. the repo has no PRs yet).
#   3. The release's real asset list (`gh release view`) — only assets
#      actually attached are listed in Downloads. Without `gh`, the three
#      standard assets are assumed (CI always uploads all three).
#
# The output is deterministic: re-running it for the same tag produces the
# same body, so the workflow can safely re-apply it on every run.
set -euo pipefail

TAG=${1:?tag required}
VERSION=${2:?version required}
PREV_TAG=${3:-"-"}
[ -z "$PREV_TAG" ] && PREV_TAG="-"
PRERELEASE=${4:-false}
REPO="bangmujer/misterdownloadmanager-multiplatform"
BASE_URL="https://github.com/$REPO"

# --- CHANGELOG.md excerpt ---------------------------------------------------
# Print the bullets of subsection $1 ("Added"|"Changed"|"Fixed") from the
# "## $VERSION" block of CHANGELOG.md, or nothing when absent.
changelog_bullets() {
  local section="$1"
  [ -f CHANGELOG.md ] || return 0
  awk -v ver="$VERSION" -v section="$section" '
    /^## / { in_ver = ($2 == ver); in_sub = 0; next }
    in_ver && /^### / { in_sub = ($2 == section); next }
    in_ver && in_sub && NF { print }
  ' CHANGELOG.md
}

# --- GitHub-generated PR notes ---------------------------------------------
# Print the categorized PR sections from generate-notes, without its
# "What's Changed" heading and without its Full Changelog line.
# Prints nothing when gh is missing, the call fails, or there are no PRs.
generated_pr_notes() {
  command -v gh >/dev/null 2>&1 || return 0
  local args=(-f "tag_name=$TAG" -f "target_commitish=main")
  [ "$PREV_TAG" != "-" ] && args+=(-f "previous_tag_name=$PREV_TAG")
  local body
  body=$(gh api "repos/$REPO/releases/generate-notes" "${args[@]}" --jq .body 2>/dev/null || true)
  [ -n "$body" ] || return 0
  body=$(printf '%s\n' "$body" | sed -e '/^## What'"'"'s Changed/d' -e '/^\*\*Full Changelog\*\*/d')
  printf '%s\n' "$body" | grep -qE '^[*-] ' || return 0
  printf '%s\n' "$body"
}

# --- Asset list --------------------------------------------------------------
# Names of the assets actually attached to this release, one per line.
release_assets() {
  if command -v gh >/dev/null 2>&1; then
    local list
    list=$(gh release view "$TAG" --json assets --jq '.assets[].name' 2>/dev/null || true)
    [ -n "$list" ] && { printf '%s\n' "$list"; return 0; }
  fi
  printf '%s\n' MisterDownloadManager.apk MisterDownloadManager-Windows-Setup.exe MisterDownloadManager-linux.deb
}

# --- Full Changelog link ------------------------------------------------------
if [ "$PREV_TAG" != "-" ]; then
  if [ "$TAG" = "latest" ]; then
    COMPARE_URL="$BASE_URL/compare/$PREV_TAG...v$VERSION"
  else
    COMPARE_URL="$BASE_URL/compare/$PREV_TAG...$TAG"
  fi
else
  if [ "$TAG" = "latest" ]; then
    COMPARE_URL="$BASE_URL/commits/v$VERSION"
  else
    COMPARE_URL="$BASE_URL/commits/$TAG"
  fi
fi

# --- Assemble ------------------------------------------------------------------
{
  if [ "$TAG" = "latest" ]; then
    echo "Rolling release — always the newest Mister Download Manager build (currently v$VERSION)."
    echo
    echo "See the versioned release: $BASE_URL/releases/tag/v$VERSION"
    echo
  fi
  echo "Mister Download Manager $VERSION — multiplatform (Android, Windows, Linux). Browser + downloader (YouTube, MEGA, Terabox, short-link resolver) + download history."
  echo
  if [ "$PRERELEASE" = "true" ]; then
    echo "> **Pre-release:** this build is not stable yet. Expect rough edges; please report problems in the issue tracker."
    echo
  fi

  ADDED=$(changelog_bullets Added)
  CHANGED=$(changelog_bullets Changed)
  FIXED=$(changelog_bullets Fixed)
  if [ -n "$ADDED" ]; then
    echo "## What's New"
    echo
    printf '%s\n' "$ADDED"
    echo
  fi
  if [ -n "$CHANGED" ]; then
    echo "## Improvements"
    echo
    printf '%s\n' "$CHANGED"
    echo
  fi
  if [ -n "$FIXED" ]; then
    echo "## Bug Fixes"
    echo
    printf '%s\n' "$FIXED"
    echo
  fi

  PR_NOTES=$(generated_pr_notes)
  if [ -n "$PR_NOTES" ]; then
    echo "## Changes from pull requests"
    echo
    printf '%s\n' "$PR_NOTES"
    echo
  fi

  echo "## Downloads"
  echo
  echo "| Platform | File |"
  echo "|---|---|"
  while IFS= read -r asset; do
    case "$asset" in
      MisterDownloadManager.apk) echo "| Android | [MisterDownloadManager.apk]($BASE_URL/releases/download/$TAG/MisterDownloadManager.apk) |" ;;
      MisterDownloadManager-Windows-Setup.exe) echo "| Windows | [MisterDownloadManager-Windows-Setup.exe]($BASE_URL/releases/download/$TAG/MisterDownloadManager-Windows-Setup.exe) |" ;;
      MisterDownloadManager-linux.deb) echo "| Linux (.deb) | [MisterDownloadManager-linux.deb]($BASE_URL/releases/download/$TAG/MisterDownloadManager-linux.deb) |" ;;
    esac
  done <<EOF
$(release_assets)
EOF
  echo
  echo "## Compatibility"
  echo
  echo "- **Android** 7.0 (API 24) or later — APK includes arm64-v8a, armeabi-v7a, and x86_64 (debug-signed; allow install from unknown sources)"
  echo "- **Windows** 10 or later, 64-bit (x64) — installer is unsigned, SmartScreen may warn"
  echo "- **Linux** 64-bit (x64), Debian/Ubuntu (.deb), needs GTK 3 + CEF system libraries (pulled in automatically by the .deb)"
  echo
  echo "## Installation Notes"
  echo
  echo "- **Android:** download the APK, allow install from unknown sources, install."
  echo "- **Windows:** run the installer and follow the wizard."
  echo "- **Linux:** \`sudo dpkg -i MisterDownloadManager-linux.deb\` (Debian/Ubuntu)."
  echo
  echo "## Full Changelog"
  echo
  echo "$COMPARE_URL"
}
