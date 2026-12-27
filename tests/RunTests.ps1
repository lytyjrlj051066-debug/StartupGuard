# All fixtures and binaries stay in a unique child of OutputRoot or .test-work.
[CmdletBinding()]
param(
    [ValidateSet('check','counts','portable','preview','conditions')]
    [string[]]$Suite = @('check','counts','portable','preview','conditions'),
    [string]$OutputRoot
)
$ErrorActionPreference = 'Stop'
$source = Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$root = if ($OutputRoot) { [IO.Path]::GetFullPath($OutputRoot) } else { Join-Path (Split-Path -Parent $PSScriptRoot) '.test-work' }
$base = Join-Path $root ([guid]::NewGuid().ToString('N'))
$bin = Join-Path $base 'bin'
$previousTemp = $env:TEMP
$previousTmp = $env:TMP
$refs = @('System', 'System.Core', 'System.Web.Extensions', 'System.Security', 'System.Xml', 'System.Xml.Linq',
          'System.Management', 'System.Drawing', 'System.Windows.Forms', 'Microsoft.CSharp', 'System.Xaml',
          'WPF\PresentationCore', 'WPF\WindowsBase', 'WPF\PresentationFramework') |
          ForEach-Object { "/reference:$framework\$_.dll" }
$files = @(Get-ChildItem -LiteralPath $source -File -Filter '*.cs' | ForEach-Object { $_.FullName })
New-Item -Path $bin, "$base\src", "$base\tmp", "$base\tests" -ItemType Directory | Out-Null
Copy-Item -LiteralPath "$source\Guard.ico" -Destination "$base\src"
Push-Location -LiteralPath $base
try {
    $env:TEMP = "$base\tmp"
    $env:TMP = $env:TEMP
    foreach ($name in $Suite) {
        Write-Host "Suite: $name"
        $test = Join-Path $PSScriptRoot "$name.cs"
        $exe = Join-Path $bin "$name.exe"
        & "$framework\csc.exe" /noconfig /nologo /codepage:65001 /langversion:5 /optimize+ /platform:x64 /win32manifest:"$source\app.manifest" /target:exe /main:StartupGuard.Tester /out:"$exe" $refs $files $test
        if ($LASTEXITCODE -ne 0) { throw "Cannot compile $name" }
        & $exe
        $code = $LASTEXITCODE
        if ($name -eq 'check' -and (Test-Path -LiteralPath "$base\tests\checks\tests.txt")) {
            Get-Content -LiteralPath "$base\tests\checks\tests.txt" -Encoding UTF8
        }
        if ($code -ne 0) { throw "Tests failed in $name ($code)" }
    }
    Write-Host "Test files: $base"
} finally {
    Pop-Location
    $env:TEMP = $previousTemp
    $env:TMP = $previousTmp
}
