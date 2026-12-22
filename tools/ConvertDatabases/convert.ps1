param([string] $DotNet = 'dotnet')
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$work = Join-Path ([IO.Path]::GetTempPath()) ("upconvert-" + [guid]::NewGuid().ToString('N'))
[void] (New-Item -ItemType Directory $work)
try {
    # Work on a copy: opening an .mdb can modify it.
    Copy-Item "$repo/DB/cvn.mdb" "$work/cvn.mdb"
    & "$env:WINDIR/SysWOW64/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot/export.ps1" -Mdb "$work/cvn.mdb" -Out "$work/cvn.xml" -Tables 'cvn,referencecvn'
    if ($LASTEXITCODE) { throw 'Export from Access failed.' }
    & $DotNet run --project "$PSScriptRoot/ConvertDatabases.csproj" -- "$work/cvn.xml" "$repo/DB/cvn.sqlite"
    if ($LASTEXITCODE) { throw 'Writing SQLite failed.' }
}
finally { Remove-Item -Recurse -Force $work }
