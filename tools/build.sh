#!/usr/bin/env bash
# Tests, builds, starts and packages the cross-platform preview for the machine it runs on.
# Works on Linux, macOS and Windows (Git Bash). Needs the .NET 10 SDK; set DOTNET if it is not on the PATH.
# The package ends up in artifacts/packages. Any failing step stops the script.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
DOTNET="${DOTNET:-dotnet}"
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

case "$(uname -m)" in
  x86_64|amd64) arch=x64 ;;
  arm64|aarch64) arch=arm64 ;;
  *) echo "Unsupported processor: $(uname -m)" >&2; exit 1 ;;
esac
case "$(uname -s)" in
  Linux) rid=linux-$arch ;;
  Darwin) rid=osx-$arch ;;
  MINGW*|MSYS*) rid=win-$arch ;;
  *) echo "Unsupported system: $(uname -s)" >&2; exit 1 ;;
esac

echo "== Tests ($rid)"
"$DOTNET" run --project tests/UniversalPatcher.Tests -c Release

echo "== Roadmap check"
"$DOTNET" run --project tools/Parity -c Release -- selftest | tail -n 1
"$DOTNET" run --project tools/Parity -c Release -- check

echo "== Publish"
out=artifacts/publish/$rid/UniversalPatcher
rm -rf "artifacts/publish/$rid"
"$DOTNET" publish src/UniversalPatcher.App -c Release -r "$rid" --self-contained -o "$out" -v q

echo "== Start the published program"
runner=()
no_display=
case "$rid" in
  linux-*)
    if [ -z "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]; then
      if command -v xvfb-run > /dev/null; then runner=(xvfb-run -a); else no_display="no display and no xvfb"; fi
    fi ;;
  osx-*)
    # Over SSH a window can only open when the same user is logged in at the screen.
    [ "$(stat -f %Su /dev/console)" = "$(id -un)" ] || no_display="$(id -un) is not logged in at the screen" ;;
esac
if [ -n "$no_display" ]; then
  started="NOT TESTED ($no_display)"
else
  log=artifacts/start-$rid.log
  ${runner[@]+"${runner[@]}"} "$out/UniversalPatcher" > "$log" 2>&1 &
  pid=$!
  sleep 10
  if ! kill -0 "$pid" 2> /dev/null; then
    cat "$log" >&2
    echo "The program exited within 10 seconds of starting." >&2
    exit 1
  fi
  kill "$pid" 2> /dev/null || true
  wait "$pid" 2> /dev/null || true
  started="still running after 10 seconds"
fi
echo "$started"

echo "== Package"
mkdir -p artifacts/packages
package=artifacts/packages/UniversalPatcher-$rid.tar.gz
tar -czf "$package" -C "artifacts/publish/$rid" UniversalPatcher
ls -l "$package"

echo "== Finished on $rid"
echo "Tests and roadmap check: passed"
echo "Starting the program:    $started"
