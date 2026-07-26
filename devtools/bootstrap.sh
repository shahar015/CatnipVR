#!/usr/bin/env bash
# Re-fetch the git-ignored prerequisites the device/converter work needs.
# Safe to re-run: every step is skipped if its output already exists.
#
#   bash devtools/bootstrap.sh
#
# What it CANNOT restore is called out at the end -- read that section.
set -uo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TOOLS="$REPO/tools"
LEMON_VER="0.6.5.1"
UNITY_DEPS_VER="2022.3.62"   # 3-component: the deps repo has no per-patch-letter tags
MODKIT_URL="https://github.com/Qkrisi/ktanemodkit.git"

mkdir -p "$TOOLS/pristine" "$TOOLS/unity-deps/$UNITY_DEPS_VER" "$REPO/external"

say()  { printf '\n=== %s\n' "$1"; }
have() { [ -s "$1" ]; }

say "LemonLoader $LEMON_VER installer + melon_data"
for a in lemoninstaller-win-x64.zip melon_data.zip; do
  dest="$TOOLS/pristine/$a"
  if have "$dest"; then
    echo "  skip  $a ($(stat -c%s "$dest") bytes)"
  else
    echo "  get   $a"
    curl -sSfL -o "$dest" \
      "https://github.com/LemonLoader/MelonLoader/releases/download/$LEMON_VER/$a" \
      || { echo "  FAIL  $a"; rm -f "$dest"; }
  fi
done

say "Extract installer (provides MelonLoader.Installer.Core.dll + its deps)"
if [ -s "$TOOLS/lemoninstaller/MelonLoader.Installer.Core.dll" ]; then
  echo "  skip  already extracted"
elif have "$TOOLS/pristine/lemoninstaller-win-x64.zip"; then
  mkdir -p "$TOOLS/lemoninstaller"
  unzip -oq "$TOOLS/pristine/lemoninstaller-win-x64.zip" -d "$TOOLS/lemoninstaller"
  echo "  ok    $(ls "$TOOLS/lemoninstaller" | wc -l) entries"
else
  echo "  SKIP  installer zip missing"
fi

say "Unity dependency libunity.so (arm64-v8a, $UNITY_DEPS_VER)"
# NOTE: assets are per-ABI files named libunity.so.<abi> -- NOT a <ver>.zip (that 404s).
dest="$TOOLS/pristine/libunity.so"
if have "$dest"; then
  echo "  skip  ($(stat -c%s "$dest") bytes)"
else
  curl -sSfL -o "$dest" \
    "https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/download/$UNITY_DEPS_VER/libunity.so.arm64-v8a" \
    && echo "  ok    $(stat -c%s "$dest") bytes" \
    || { echo "  FAIL"; rm -f "$dest"; }
fi
cp -n "$dest" "$TOOLS/unity-deps/$UNITY_DEPS_VER/libunity.so" 2>/dev/null || true

say "KTaNE ModKit (Qkrisi fork, Unity 2017.4.22f1)"
if [ -d "$REPO/external/ktanemodkit/.git" ]; then
  echo "  skip  already cloned"
else
  git clone --depth 1 "$MODKIT_URL" "$REPO/external/ktanemodkit" 2>&1 | tail -1
fi

say "Build the dev tools"
for p in patchdriver interopfix; do
  ( cd "$REPO/devtools/$p" && dotnet build -v q --nologo >/dev/null 2>&1 \
      && echo "  ok    $p" || echo "  FAIL  $p (see: cd devtools/$p && dotnet build)" )
done

cat <<'EOF'

=== NOT restorable by this script -- act on these ===

1. backups/clean-apk-<date>/base.apk  (the known-clean Meta-store baseline, ~150 MB)
   Copy it from the other machine. It is deliberately NOT in git: copyrighted game
   code. Re-obtaining it otherwise means reinstalling KTaNE from the Meta store and
   re-pulling, because the headset currently has a PATCHED build installed.
   Verify provenance before trusting a copy:
     - lib/arm64-v8a must NOT contain libfrda.so / libscript.so (VRP repack tells)
     - installerPackageName should be com.oculus.ocms

2. Unity 2022.3.62f3 + Android Build Support (Android SDK & NDK Tools, OpenJDK).
   Needed only for the converter track (Spikes 0-2). Interactive install.

3. Android platform-tools (adb) and the .NET 8 SDK, if this machine lacks them.
   adb is expected at %LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe

Then read HANDOFF.md -- "Pending experiment" is the next action.
EOF
