# LegacyOracle

Runs the **original** UniversalPatcher code (upstream commit `f49d4dd`, .NET Framework, WinForms) on synthetic images and
writes what it reports to `tests/golden/*.json`. The port is compared with those files. Windows only, not part of the port.

There are no real calibration files here. `tests/Shared/SyntheticBin.cs` builds every image from the app's own XML
configuration, and the same source runs in the tests, so the images are not stored: `tests/golden/inputs.sha256` has their hashes.

## Regenerate

Needs Visual Studio 2019 or later MSBuild with the .NET Framework 4.0 targeting pack, and Git Bash. Run it in the
repository root. `W` is any folder outside of the repository.

```bash
export MSYS_NO_PATHCONV=1
W=C:/temp/oracle; mkdir -p $W/export
MSBUILD="/c/Program Files (x86)/Microsoft Visual Studio/2019/Enterprise/MSBuild/Current/Bin/MSBuild.exe"

# 1. The original, from the commit and not from the working tree
git archive f49d4dd Source UpTools XML DB Images Icons gmkeylib.dll DotNetZip.dll | tar -x -C $W/export
mkdir -p $W/export/Source/bin/Debug
cp -r $W/export/Images $W/export/Icons $W/export/gmkeylib.dll $W/export/DotNetZip.dll $W/export/Source/bin/Debug/
"$MSBUILD" $W/export/Source/UniversalPatcher.csproj /v:m /p:Configuration=Debug /p:Platform=AnyCPU /p:PostBuildEvent= "/p:OutputPath=$W/legacy/"

# 2. This tool
"$MSBUILD" tools/LegacyOracle/LegacyOracle.csproj /v:m "/p:LegacyDir=$W/legacy" "/p:OutputPath=$W/tool/" "/p:IntermediateOutputPath=$W/obj/"

# 3. The golden files (about half a minute)
$W/tool/LegacyOracle.exe --data $W/export --out tests/golden
```

`--only <text>` runs the cases whose name contains the text, `--bins <folder>` keeps the images, `--list` shows the names.
`PostBuildEvent` must be empty: it would copy the exe to the root folder. When a case is removed, delete its json by hand.

## What is recorded

`file, size, configFile, os, segments[], fixed { needFix, sha256 }, log[]`

- Segment values are the texts of the `SegmentInfo` getters, untrimmed. `!Name` is the exception that the getter threw.
- `cs1Ok` / `cs2Ok` compare the numbers like `PcmFile.GetInfo` does. `null`: no checksum method, or no stored value.
- `eepromKey` is only for the GM eeprom segment. There the original returns the same text as `cs1`.
- `fixed` is the image after `FixCheckSums()`. Nothing is saved by the original here.
- `log` has the messages of opening the file and fixing the checksums. Two things are changed: the application folder is
  `<app>/` with `/` separators, and source line numbers in error messages are `line #:`.

## How the original is run

- Built from the unmodified commit, as x86: Jet and `gmkeylib.dll` are 32-bit. `cvn.mdb` is loaded through Jet 4.0
  (`stock` depends on it), and the tool stops if its tables are empty.
- Default settings, never the saved ones of the user. No windows. A case which takes over 3 minutes fails (open dialog).
- Every case gets a new process and a clean temporary copy of `XML` and `DB`, because opening a file changes them:
  it creates `*-platform.xml`, adds lines to `GM-V6.txt` and updates `cvn.mdb`. The logs are those of a first opening.
