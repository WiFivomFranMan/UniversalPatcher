# UniversalPatcher on Windows, macOS and Linux (preview)

A working example of UniversalPatcher running natively on all three systems, with .NET 10 and
[Avalonia](https://avaloniaui.net/). No Wine involved.

**What it does today:**

- Open `.bin`, `.cal`, `.tun`, `.phz` and `.ols` files (button, menu, drag and drop, or command line), detect the
  platform or use a segment config of your choice, and show the segments with part numbers, versions, addresses,
  stock status and checksum results.
- Fix checksums, for the open file or for many files at once, and save as `.bin`, `.cal` or `.phz`,
  or as `.tun` if it was opened from one.
- Write the same file info text to the log as the original.

Saved files are compared byte for byte with the ones the original writes (`tests/golden`, made with
`tools/LegacyOracle`). Keep a copy of your files anyway: this is a preview.

**Different on purpose:**

- A checksum that cannot be calculated is left alone. The original writes `FFFF` over it and reports it as fixed.
- After saving, the file is read back and compared.
- Closing the window or opening another file asks about unsaved changes.
- Fixing many files always detects the type of each one, and only writes the files that changed.

**What it does not do yet:** everything else, such as the Tuner, the Logger, patches and the settings window. The
[roadmap](../docs/port/ROADMAP.md) lists every feature of the original and its [status](../docs/port/STATUS.md).

## How it is built

- `UniversalPatcher.Core` is the original engine. It compiles the files in `Source/` directly instead of
  copying them, so a fix there reaches both programs. The few Windows-only parts are inside
  `#if !CROSSPLATFORM`, which leaves the original program's code as it was.
- `UniversalPatcher.App` is the new window.
- `Core/Compat` holds small working replacements for the Windows Forms types the engine uses. A Windows Forms
  type without a replacement fails to compile, and a dialog the new program does not have yet raises an error.
- Compiling proves nothing about code that talks to Windows directly. J2534 drivers are looked up in the Windows
  registry and loaded with `kernel32.dll`. That code is in the engine and fails on macOS and Linux when it is
  called. The roadmap lists it as not done.
- `DB/cvn.sqlite` holds the same data as `DB/cvn.mdb`, converted with `tools/ConvertDatabases`, because Access
  files can only be read on Windows.

The original program in `Source/` still builds as before, for .NET Framework 4.0. It stays the version for
Windows XP, 7 and 8: .NET 10 needs a newer Windows.

## Build and run

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then from the repository root:

```
dotnet run --project src/UniversalPatcher.App
dotnet run --project src/UniversalPatcher.App -- path/to/file.bin
```

Everything at once (tests, roadmap check, package, starting the packaged program for 10 seconds), on the machine
it runs on:

```
bash tools/build.sh
```

Only the tests, including the window drawn off-screen (screenshots go to `artifacts/screenshots`):

```
bash tools/test.sh
```
