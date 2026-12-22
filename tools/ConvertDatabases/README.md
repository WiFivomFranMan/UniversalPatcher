# ConvertDatabases

Turns the original Access databases into SQLite, which works on Windows, macOS and Linux.
Only needed again when `DB/cvn.mdb` changes. Runs on Windows, because reading `.mdb` needs
Microsoft's 32-bit Jet driver (part of Windows).

```powershell
powershell -ExecutionPolicy Bypass -File tools/ConvertDatabases/convert.ps1
```

`export.ps1` runs in 32-bit PowerShell and writes the tables to a temporary file. The .NET tool then
writes `DB/cvn.sqlite` and compares every value with the export before replacing the old file.
