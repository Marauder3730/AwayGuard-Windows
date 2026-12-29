#requires -Version 5.1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
if (-not [Environment]::Is64BitProcess -or $env:OS -ne 'Windows_NT') {
    throw '请在 Windows 11 x64 上使用 64 位 PowerShell。'
}
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$meta = Join-Path $env:windir 'System32\WinMetadata'
$refs = @('Windows.Foundation','Windows.Media','Windows.Graphics','Windows.Storage','Windows.Devices','Windows.Security') |
    ForEach-Object { "/reference:$meta\$_.winmd" }
$refs += @('System.Runtime','System.Runtime.InteropServices.WindowsRuntime') |
    ForEach-Object { "/reference:$framework\$_.dll" }
$common = @('/nologo','/utf8output','/codepage:65001','/warn:4','/warnaserror','/optimize+','/platform:x64',
    '/r:System.Security.dll','/r:System.Drawing.dll')
$work = Join-Path $PSScriptRoot 'out\tests'
$preview = Join-Path $PSScriptRoot 'out\previews'
$bin = Join-Path $PSScriptRoot 'out\bin'
foreach ($folder in @($work,$preview,$bin)) {
    $null=New-Item -ItemType Directory -Path $folder -Force
}
function Invoke-AwayBuildStep {
    param([string]$Program,[string[]]$Parameters)
    & $Program @Parameters
    if ($LASTEXITCODE -ne 0) { throw "$Program returned $LASTEXITCODE" }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    $icon=Join-Path $work 'Guard.ico'
    # Deliberately exclude the real forms, platform calls and camera from the controller simulations.
    Invoke-AwayBuildStep $compiler ($common+@('/noconfig','/t:exe','/r:System.dll','/r:System.Core.dll',
        '/main:AwayGuard.Simulation',"/out:$work\Sim.exe",'src\Archive.cs','src\Flow.cs','src\CameraPolicy.cs',
        'src\Guard.cs','tests\Simulation.cs'))
    Invoke-AwayBuildStep "$work\Sim.exe"
    Invoke-AwayBuildStep $compiler ($common+$refs+@('/t:exe','/main:AwayGuard.TestSynthetic',"/out:$work\Synthetic.exe",
        'src\Camera.cs','src\CameraPolicy.cs','tests\TestSynthetic.cs'))
    Invoke-AwayBuildStep "$work\Synthetic.exe"
    $sources = @(Get-ChildItem -LiteralPath 'src' -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
    Invoke-AwayBuildStep $compiler ($common+$refs+@('/t:exe','/define:GUARD_TEST','/main:AwayGuard.Verify',
        "/out:$work\Verify.exe",'tests\Verify.cs','tests\ArchiveTests.cs')+$sources)
    Invoke-AwayBuildStep "$work\Verify.exe" @($preview,$icon)
    Invoke-AwayBuildStep $compiler ($common+$refs+@('/t:winexe',"/win32icon:$icon","/out:$bin\AwayGuard.exe")+$sources)
    $files=@('AwayGuard.exe','QuickStart.txt','LICENSE.txt','信号.ps1')
    foreach($name in $files[1..3]) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination (Join-Path $bin $name) -Force
    }
    $zip = Join-Path $PSScriptRoot 'out\AwayGuard-win-x64.zip'
    $manifest = Join-Path $PSScriptRoot 'out\SHA256SUMS.txt'
    $members=@($files | ForEach-Object { Join-Path $bin $_ })
    Compress-Archive -LiteralPath $members -DestinationPath $zip -CompressionLevel Optimal -Force
    $checksums=foreach($file in (@($zip)+$members)) {
        $hash=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $([IO.Path]::GetFileName($file))"
    }
    [IO.File]::WriteAllLines($manifest,[string[]]$checksums,[Text.UTF8Encoding]::new($false))
    $checksums
    Write-Host "已完成构建和测试  $zip"
} finally {
    Pop-Location
}
