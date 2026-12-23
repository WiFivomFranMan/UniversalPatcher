# UniversalPatcher on Windows, macOS and Linux: roadmap

The goal is the same application, native on all three systems: the engine on .NET 10 and the windows rebuilt with Avalonia.
The original source stays in `Source/` and remains the reference. Engine files are shared with the new build, not copied, so fixes made there reach both.

Current numbers are in [STATUS.md](STATUS.md). Every single item is in [ledger/](ledger/), one file per original window.

## How nothing gets lost

`tools/Parity` reads the original source and lists what it does: every button, menu item, event, input field, window, setting, command-line argument, script command, file format and device, plus the methods and classes behind them and the functions they use from Windows and other native libraries. That is 4,099 items, 2,568 of which a user can see or operate.

`parity check` fails when:

- something in the original is missing from the ledger, or has no milestone
- an item is marked `done` without existing code **and** a test that names the item and asserts something
- that test does not mention the code, and no note says how it gets there (`Test: ...`)
- a button, menu item or window is marked `done` with engine code only
- an item is marked `done` and the original has changed since it was compared
- a window is marked `done` while any of its items is still open
- an engine class is marked `done` while some of its members are compiled out of the new build
- the new code contains a stub: "not implemented", TODO notes, methods that are empty or always return the same value, commands that only show a message, check a condition or throw, swallowed errors, code that can never run, or buttons and menu items that lead nowhere
- a file shared with the original does less in the new build: it gives up, returns early, or leaves lines out without a replacement

An exception to the last two needs a line with the reason in [stub-allow.csv](stub-allow.csv). A line that is no longer needed fails the check. So does one that waits for an item once that item is no longer open.

### Definition of done

| Status | Meaning | Required |
|---|---|---|
| `todo` | Not started | |
| `partial` | Usable, but not everything the original does | The code, and a note saying exactly what is missing |
| `done` | Does what the original does | The code, a test marked `[Trait("Parity", "<id>")]`, and a comparison with the current original |
| `blocked` | Cannot proceed | The reason |
| `dropped` | Will not be ported | Who approved it, and why |

Only the project owner can approve `dropped`. The check proves that code and a test exist and that the test uses the code, or that somebody wrote down how it does. It cannot prove that the test is a good one or that the note is right, so reviews still compare each window with the original.

### Commands

Run from the repository root with the .NET 10 SDK:

```
dotnet run --project tools/Parity -- check
dotnet run --project tools/Parity -- list --milestone M1 --status todo
dotnet run --project tools/Parity -- set "<id>" done --impl Class.Method --test TestClass.Method
dotnet run --project tools/Parity -- inventory      # after the original source changes
dotnet run --project tools/Parity -- report         # refresh STATUS.md
dotnet run --project tools/Parity -- selftest       # prove that every rule works
```

`check` does not run the tests; run `dotnet test` as well.

## Milestones

Features are what a user can see or operate. Which item belongs where is set in [milestones.csv](milestones.csv).

| | Milestone | Features | Finished when |
|---|---|---:|---|
| **M0** | **Proof of concept** | 26 | A bin opens on all three systems, its platform is detected, and segments and checksum status match the original |
| **M1** | **File info, checksum fix, save** | 183 | Bins can be checked, fixed and saved; settings and the main window work |
| **M2** | **Tuner** | 917 | Table list, table editor, compare, import/export and mass editing replace the original for daily tuning |
| **M3** | **Remaining Patcher tools** | 458 | Patches, segment swap and extract, XML editors, checksum research |
| **M4** | **Databases** | 48 | CVN, TinyTuner and V6 cross-reference data can be read and edited without Microsoft Access drivers |
| **M5** | **Logger, serial devices** | 584 | Logging, profiles, DTCs, scripts and consoles work with serial and network adapters |
| **M6** | **Graphs, dashboard, histogram** | 173 | Live and recorded data can be charted |
| **M7** | **J2534 and other hardware** | 161 | J2534 where a driver exists, FTDI, GM 5-byte keys, reading and writing a PCM |
| **M8** | **Packaging** | 18 | Signed, installable downloads for each system |

M2 and M5 are by far the largest and will be split into smaller steps when they start. M4 only depends on M1, and M5 does not depend on M2 to M4, so they can move forward side by side.

## Risks

| Risk | Affects | Plan |
|---|---|---|
| `gmkeylib.dll` is referenced as a 32-bit Windows library and its source is not in this repository | GM 5-byte keys (M7) | Needs the author: source, a cross-platform build, or a service. Without it the feature stays Windows only |
| J2534 drivers are Windows DLLs from each vendor, found through the registry | J2534 console and logging (M7) | Keep on Windows; support other systems per vendor where a driver exists; recommend serial adapters elsewhere |
| `cvn.mdb`, `TinyTuner.mdb` and `V6CrossRef.mdb` need Microsoft's Jet driver | Stock CVN status (needed from M0), databases (M4) | Convert to SQLite and keep a way to import existing `.mdb` files |
| `UpTools.dll` (checksum search) is C++ written against the Windows API | Checksum research (M3) | Source is included: port its five functions to C#, then compare results and speed |
| Microsoft's WinForms charting does not exist outside Windows | Logger graphs, table graph, segment view (M2, M3, M6) | Choose one cross-platform chart library and test it early with long logs |
| Writing to a PCM goes through `PcmHammer.exe`, a Windows program | Read/Write PCM (M7) | Coordinate with the PCM Hammer project |
| Large editable grids are the heart of the Tuner | M2 | Prototype the table editor first, with the biggest real tables |
| Few sample bins can be shared publicly | All comparisons with the original | Testers run the same bins through both versions and compare the reports |
| Text files (XDF, CSV, XML, reports) get the line endings of the system they are written on | Every export (M1 to M7) | Write Windows line endings everywhere, as the original does. Only a run on Linux or macOS shows a mistake |

A mistake in a checksum or a saved bin can damage a control module. Anything that writes bins or talks to a vehicle must be compared byte for byte with the original before it is marked `done`. The comparison has to pass on Linux and macOS too: line endings, for example, cannot go wrong on Windows.

## Found while taking inventory

Differences between documentation and code:

- `Script_Commands.txt` does not mention seven commands the script engine accepts: `addtofunctmsg`, `stopperiodic`, `setconfigs`, `defaultresponses`, and the short forms `d` (delay), `t` (readtimeout) and `w` (writetimeout). Every documented command is handled.
- Three entries in `UniversalPatcher.csproj` differ from the file names in upper and lower case (`PidSearch.cs`, `frmAsk.designer.cs`, `frmTableVisDouble.designer.cs`). Windows accepts that; Linux does not.

Probably unused in the original. These stay on the list until the owner decides to drop them:

- Windows that no code opens: `frmEditFlag`, `frmImportLogFile`, `frmTableDescription`, `frmTableVis`, `frmTableVisDouble`
- 70 methods in window classes that nothing calls, marked `(never called)` in the ledger
- 48 native functions that are declared but not used, marked the same way. Most belong to the FTDI library
- Source files that are not part of the build: `CAN23LogToBin.cs`, `CanLogToBin.cs`, `LogToBin.cs`. They are not in the ledger

What the inventory cannot see:

- Menu entries created from data, such as recent files or navigator history, appear once, as the code that creates them
- Labels, tooltips, layout and colours are not listed separately
- The 80 enumerations are not listed; changes to them show up through the classes that use them
- What `gmkeylib.dll`, the FTDI library and J2534 drivers do inside. Only the functions the program asks them for are listed
- File types handled by the optional `ForeignFormats.dll` plugin are unknown, because the plugin is not in this repository
