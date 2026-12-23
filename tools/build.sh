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

step() { echo "== $1 [$(date +%H:%M:%S)]"; }

step "Tests ($rid)"
DOTNET="$DOTNET" bash tools/test.sh

step "Roadmap check"
"$DOTNET" run --project tools/Parity -c Release -- selftest | tail -n 1
"$DOTNET" run --project tools/Parity -c Release -- check

step "Publish"
out=artifacts/publish/$rid/UniversalPatcher
rm -rf "artifacts/publish/$rid"
"$DOTNET" publish src/UniversalPatcher.App -c Release -r "$rid" --self-contained -o "$out" -v q

step "Package"
# Packed before the program runs: it creates its working folders next to itself.
mkdir -p artifacts/packages
package=artifacts/packages/UniversalPatcher-$rid.tar.gz
tar -czf "$package" -C "artifacts/publish/$rid" UniversalPatcher
ls -l "$package"
# Whoever builds this should not find their name or folders in it.
if grep -rlaF -e "$PWD/" -e "$HOME/" -e "$(cygpath -w "$HOME" 2> /dev/null || echo "$HOME/")" "$out" --include='UniversalPatcher*'; then
  echo "The files above contain a folder name of this computer." >&2
  exit 1
fi

step "Start the packaged program"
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
  rm -rf "artifacts/run/$rid"
  mkdir -p "artifacts/run/$rid"
  tar -xzf "$package" -C "artifacts/run/$rid"
  # All of this runs inside xvfb-run when there is no display, so the virtual screen ends when the program does.
  watch='"$0" & pid=$!; sleep 10; kill -0 "$pid" 2> /dev/null || exit 1; kill "$pid"; wait "$pid" 2> /dev/null; exit 0'
  if ! ${runner[@]+"${runner[@]}"} bash -c "$watch" "artifacts/run/$rid/UniversalPatcher/UniversalPatcher" > "$log" 2>&1; then
    cat "$log" >&2
    echo "The program did not keep running for 10 seconds." >&2
    exit 1
  fi
  started="stayed open for 10 seconds (nobody looked at the window)"
fi
echo "$started"

step "Finished on $rid"
echo "Tests and roadmap check: passed"
echo "Package:                 $package"
echo "Starting the program:    $started"
