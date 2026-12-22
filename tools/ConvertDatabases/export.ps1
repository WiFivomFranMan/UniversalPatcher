# Runs in 32-bit Windows PowerShell: the Jet driver has no 64-bit version.
param([Parameter(Mandatory)] [string] $Mdb, [Parameter(Mandatory)] [string] $Out, [Parameter(Mandatory)] [string[]] $Tables)
$ErrorActionPreference = 'Stop'
$conn = New-Object System.Data.OleDb.OleDbConnection("Provider=Microsoft.Jet.OLEDB.4.0;Mode=Read;Data Source=$Mdb")
$conn.Open()
$set = New-Object System.Data.DataSet 'export'
foreach ($name in ($Tables -split ',')) {
    $adapter = New-Object System.Data.OleDb.OleDbDataAdapter("SELECT * FROM [$name]", $conn)
    $table = New-Object System.Data.DataTable $name
    [void] $adapter.Fill($table)
    $set.Tables.Add($table)
}
$conn.Close()
$set.WriteXml($Out, [System.Data.XmlWriteMode]::WriteSchema)
