#!/usr/bin/env bash
# Gets a fresh copy of the preview and builds it with tools/build.sh. For build machines (Linux, macOS):
#   curl -fsSL https://raw.githubusercontent.com/WiFivomFranMan/UniversalPatcher/avalonia-port/tools/bootstrap.sh | bash
# Everything stays in ~/universalpatcher-build. Without a .NET 10 SDK, Microsoft's is installed in there too.
# Nothing is installed system-wide and sudo is never used.
set -euo pipefail

main() {
  local branch=${UP_BRANCH:-avalonia-port}
  local work=${UP_BUILD_DIR:-$HOME/universalpatcher-build}
  mkdir -p "$work"
  cd "$work"

  echo "== Download ($branch) [$(date +%H:%M:%S)]"
  rm -rf source.new
  mkdir source.new
  curl -fsSL "https://codeload.github.com/WiFivomFranMan/UniversalPatcher/tar.gz/refs/heads/$branch" | tar -xz -C source.new --strip-components 1
  rm -rf source
  mv source.new source

  local sdk
  for sdk in "${DOTNET:-}" "$(command -v dotnet || true)" "$HOME/.dotnet/dotnet" "$work/dotnet/dotnet"; do
    if [ -n "$sdk" ] && [ -x "$sdk" ] && "$sdk" --list-sdks 2> /dev/null | grep '^10\.' > /dev/null; then
      DOTNET=$sdk
      break
    fi
    DOTNET=
  done
  if [ -z "$DOTNET" ]; then
    echo "== Install the .NET 10 SDK in $work/dotnet [$(date +%H:%M:%S)]"
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o dotnet-install.sh
    bash dotnet-install.sh --channel 10.0 --install-dir "$work/dotnet" --no-path > dotnet-install.log 2>&1 || { tail -n 20 dotnet-install.log >&2; exit 1; }
    DOTNET=$work/dotnet/dotnet
  fi
  # "10.0.100 [/usr/lib/dotnet/sdk]": the dotnet command itself can be a link or a script somewhere else.
  DOTNET_ROOT=$("$DOTNET" --list-sdks | sed -n 's/^10\.[^[]*\[\(.*\)[\\/]sdk\]$/\1/p' | tail -n 1)
  export DOTNET DOTNET_ROOT
  echo "SDK $("$DOTNET" --version)"

  # From here on nothing reads the piped script, so stdin is closed.
  bash source/tools/build.sh < /dev/null
}

main
