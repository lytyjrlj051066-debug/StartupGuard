# Run in a fresh x64 Windows PowerShell 5.1 process, with three trusted, reviewed builds.
# Only synthetic data is created, read and removed. A separate directory and log are made per run.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$V110,
    [Parameter(Mandatory=$true)][string]$V111,
    [Parameter(Mandatory=$true)][string]$V112,
    [Parameter(Mandatory=$true)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop' -or -not [Environment]::Is64BitProcess) {
    throw 'Use x64 Windows PowerShell 5.1.'
}
function Get-MigrationPath([string]$Value) {
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Value)
    if ($path -notmatch '^[A-Za-z]:\\' -or [IO.DriveInfo]::new($path.Substring(0,3)).DriveType -ne 'Fixed') {
        throw 'Local fixed drive paths required.'
    }
    for ($item = $path; $item; $item = [IO.Path]::GetDirectoryName($item)) {
        if (([IO.Directory]::Exists($item) -or [IO.File]::Exists($item)) -and
            ([IO.File]::GetAttributes($item) -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Linked paths are not supported.'
        }
    }
    return $path
}
$legacy = Get-MigrationPath $V110
$prior = Get-MigrationPath $V111
$current = Get-MigrationPath $V112
$root = Get-MigrationPath $OutputDirectory
foreach ($inputFile in @($legacy, $prior, $current)) {
    if (-not [IO.File]::Exists($inputFile)) { throw 'Missing input assembly.' }
    if (($root.TrimEnd('\') + '\').StartsWith([IO.Path]::GetDirectoryName($inputFile) + '\',
                                               [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Output must be separate from the assembly directories.'
    }
}
$run = [IO.Path]::Combine($root, 'run-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($run)
$savedTemp, $savedTmp = $env:TEMP, $env:TMP
try {
    $env:TEMP = $run
    $env:TMP = $run
    $source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Migration.cs'), [Text.Encoding]::UTF8)
    Add-Type -TypeDefinition $source -Language CSharp -ReferencedAssemblies System.dll,System.Core.dll
    [GuardMigration.Acceptance]::Run($legacy, $prior, $current, $run)
    [IO.File]::ReadAllText((Join-Path $run 'migration.log'))
} finally {
    $env:TEMP = $savedTemp
    $env:TMP = $savedTmp
}
