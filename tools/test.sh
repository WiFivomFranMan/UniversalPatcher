#!/usr/bin/env bash
# Runs all tests, split over several processes that run at the same time. Arguments go to "dotnet build".
# The engine keeps its state in static fields, so within one process the tests run one after another.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../tests/UniversalPatcher.Tests"
DOTNET="${DOTNET:-dotnet}"
"$DOTNET" build -c Release -v q -nologo "$@"
logs=$(mktemp -d)
trap 'rm -rf "$logs"' EXIT
pids=()
run() { timed "$@" > "$logs/$1" 2>&1 & pids+=($!); }
timed() {
  local start=$SECONDS code=0
  "$DOTNET" exec bin/Release/net10.0/UniversalPatcher.Tests.dll "${@:2}" || code=$?
  echo "$((SECONDS - start)) s" > "$logs/$1.time"
  return $code
}
for part in 1 2 3 4; do run "part$part" -preEnumerateTheories -trait "Part=$part"; done
others=()
rest=(-preEnumerateTheories -trait- Part=1 -trait- Part=2 -trait- Part=3 -trait- Part=4)
# The slowest classes get a process of their own. "other" has whatever is not named here.
for class in WindowTests EditingTests SettingsWindowTests PatcherWindowTests StartTests LogTests; do
  run "$class" "${rest[@]}" -class "UniversalPatcher.Tests.$class"
  others+=(-class- "UniversalPatcher.Tests.$class")
done
run other "${rest[@]}" "${others[@]}"
failed=0
for pid in "${pids[@]}"; do wait "$pid" || failed=1; done
times=
for log in "$logs"/*; do
  if [[ $log == *.time ]]; then times+=" $(basename "$log" .time) $(cat "$log"),"; continue; fi
  # A process that ends without its summary line has failed too, whatever its exit code says.
  if ! grep -q "Total: [1-9].*Errors: 0, Failed: 0," "$log"; then failed=1; grep -vE "Discover|Starting|^\s+at (System|Xunit|Avalonia|Microsoft)" "$log" || true; fi
done
awk '/Total: /{gsub(",",""); for(i=1;i<NF;i++){if($i=="Total:")t+=$(i+1); if($i=="Failed:"||$i=="Errors:")f+=$(i+1); if($i=="Skipped:")s+=$(i+1)}} END{printf "Tests: %d, failed: %d, skipped: %d\n",t,f,s}' "$logs"/*
echo "Each group took:${times%,}"
exit $failed
