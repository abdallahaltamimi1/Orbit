param(
    [Parameter(Mandatory)]
    [ValidateSet('ORBIT_Phase82_DevRestore_20261203', 'ORBIT_Development')]
    [string] $Catalog,
    [string] $ConfirmLive
)

$ErrorActionPreference = 'Stop'
$server = 'DESKTOP-2SGK0CA'
if ($Catalog -eq 'ORBIT_Development' -and $ConfirmLive -ne 'VERIFY ORBIT_Development ON DESKTOP-2SGK0CA') {
    throw 'Exact read-only live verification confirmation required.'
}

function Invoke-GuardedSql([string] $Statement) {
    $guard = "SET NOCOUNT ON; IF CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'))<>N'$server' OR DB_NAME()<>N'$Catalog' THROW 51000,N'Database identity mismatch',1; "
    $output = @(sqlcmd -S localhost -d $Catalog -E -b -W -h -1 -Q ($guard + $Statement) 2>&1)
    if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
    return $output
}

$schema = @(Invoke-GuardedSql "SELECT (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory),(SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)")
if (($schema | Select-Object -First 1).Trim() -ne '33 84') { throw 'Schema head or table count drift.' }
$state = @(Invoke-GuardedSql "SELECT (SELECT COUNT(*) FROM sys.foreign_keys WHERE is_disabled=1 OR is_not_trusted=1),(SELECT COUNT(*) FROM sys.check_constraints WHERE is_disabled=1 OR is_not_trusted=1),(SELECT COUNT(*) FROM sys.indexes WHERE is_disabled=1 AND is_hypothetical=0)")
if (($state | Select-Object -First 1).Trim() -ne '0 0 0') { throw 'Disabled or untrusted constraint/index found.' }

$names = @(Invoke-GuardedSql "SELECT name FROM sys.check_constraints UNION ALL SELECT name FROM sys.foreign_keys ORDER BY name")
if ($names.Count -ne 330) { throw "Expected 330 constraints; found $($names.Count)." }
$checked = 0
foreach ($name in $names) {
    $safe = $name.Trim().Replace("'", "''")
    $result = @(Invoke-GuardedSql "DBCC CHECKCONSTRAINTS (N'$safe') WITH ALL_CONSTRAINTS")
    $lines = @($result | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if ($lines.Count -ne 1 -or $lines[0] -ne 'DBCC execution completed. If DBCC printed error messages, contact your system administrator.') {
        throw "Constraint check returned violations or unexpected output: $name : $($lines -join ' | ')"
    }
    $checked++
}
$integrity = @(Invoke-GuardedSql 'DBCC CHECKDB WITH NO_INFOMSGS, ALL_ERRORMSGS')
if (@($integrity | Where-Object { $_.Trim() }).Count -ne 0) {
    throw "DBCC CHECKDB returned unexpected output: $($integrity -join ' | ')"
}
[pscustomobject]@{
    Server = $server
    Catalog = $Catalog
    Migrations = 33
    Tables = 84
    CheckAndForeignKeysVerified = $checked
    DisabledOrUntrusted = 0
    CheckDb = 'Passed'
} | ConvertTo-Json -Compress
