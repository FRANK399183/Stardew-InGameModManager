param(
    [string]$GameDir = '',
    [string]$CscPath = '',
    [switch]$NoDeploy
)

$ErrorActionPreference = 'Stop'

function Find-StardewValleyDir {
    param([string]$Hint)
    if ($Hint -and (Test-Path $Hint)) {
        if ((Test-Path (Join-Path $Hint 'Stardew Valley.dll')) -or (Test-Path (Join-Path $Hint 'StardewModdingAPI.dll'))) {
            return (Resolve-Path $Hint).Path
        }
    }

    if ($env:STARDEW_GAME_DIR -and (Test-Path (Join-Path $env:STARDEW_GAME_DIR 'Stardew Valley.dll'))) {
        return (Resolve-Path $env:STARDEW_GAME_DIR).Path
    }

    $steamPaths = New-Object System.Collections.Generic.List[string]
    foreach ($regPath in @('HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam')) {
        if (Test-Path $regPath) {
            $props = Get-ItemProperty -Path $regPath -ErrorAction SilentlyContinue
            foreach ($propName in @('SteamPath', 'InstallPath')) {
                $val = $props.$propName
                if ($val -and (Test-Path $val)) {
                    $steamPaths.Add($val)
                }
            }
        }
    }

    $libDirs = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($sp in $steamPaths) {
        [void]$libDirs.Add($sp)
        $vdf = Join-Path $sp 'steamapps\libraryfolders.vdf'
        if (Test-Path $vdf) {
            $content = Get-Content -Path $vdf -Raw -ErrorAction SilentlyContinue
            foreach ($m in [regex]::Matches($content, '"path"\s+"([^"]+)"')) {
                $p = $m.Groups[1].Value -replace '\\\\', '\'
                if ($p -and (Test-Path $p)) {
                    [void]$libDirs.Add($p)
                }
            }
        }
    }

    foreach ($lib in $libDirs) {
        $cand = Join-Path $lib 'steamapps\common\Stardew Valley'
        if ((Test-Path (Join-Path $cand 'Stardew Valley.dll')) -and (Test-Path (Join-Path $cand 'StardewModdingAPI.dll'))) {
            return (Resolve-Path $cand).Path
        }
    }

    return $null
}

function Find-RoslynCsc {
    param([string]$Hint)
    if ($Hint -and (Test-Path $Hint)) {
        return (Resolve-Path $Hint).Path
    }

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $vsPaths = & $vswhere -latest -products * -property installationPath 2>$null
        foreach ($vp in $vsPaths) {
            if ($vp) {
                $cand = Join-Path $vp 'MSBuild\Current\Bin\Roslyn\csc.exe'
                if (Test-Path $cand) {
                    return $cand
                }
                $found = Get-ChildItem -Path $vp -Filter 'csc.exe' -Recurse -ErrorAction SilentlyContinue |
                    Where-Object { $_.FullName -match 'Roslyn\\csc\.exe$' } |
                    Select-Object -First 1
                if ($found) {
                    return $found.FullName
                }
            }
        }
    }

    $cmd = Get-Command 'csc.exe' -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }

    return $null
}

$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$sdvDir = Find-StardewValleyDir -Hint $GameDir
if (-not $sdvDir) {
    throw "Could not auto-detect Stardew Valley + SMAPI directory. Pass -GameDir '<path>' or set `$env:STARDEW_GAME_DIR."
}

$smapiInt = Join-Path $sdvDir 'smapi-internal'
$csc = Find-RoslynCsc -Hint $CscPath
if (-not $csc) {
    throw "Could not auto-detect Roslyn csc.exe (Visual Studio 2022 / Build Tools). Pass -CscPath '<path-to-csc.exe>'."
}

Write-Host "GameDir: $sdvDir"
Write-Host "Compiler: $csc"

$outDir = Join-Path $projectDir 'bin'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$outDll = Join-Path $outDir 'InGameModManager.dll'

$refs = @(
    'System.Private.CoreLib.dll',
    'System.Runtime.dll',
    'System.Collections.dll',
    'System.Linq.dll',
    'System.Linq.Expressions.dll',
    'System.IO.FileSystem.dll',
    'System.Diagnostics.Process.dll',
    'System.ComponentModel.Primitives.dll',
    'System.Text.RegularExpressions.dll',
    'System.Console.dll',
    'System.Runtime.Extensions.dll',
    'System.ObjectModel.dll',
    'System.Drawing.Primitives.dll',
    'System.Runtime.InteropServices.dll',
    'netstandard.dll',
    'Stardew Valley.dll',
    'MonoGame.Framework.dll',
    'xTile.dll',
    'StardewModdingAPI.dll'
)

$refArgs = New-Object System.Collections.Generic.List[string]
foreach ($r in $refs) {
    $p = Join-Path $sdvDir $r
    if (-not (Test-Path $p)) {
        throw "Missing reference DLL: $p"
    }
    $refArgs.Add("-r:$p")
}
$refArgs.Add("-r:" + (Join-Path $smapiInt 'SMAPI.Toolkit.CoreInterfaces.dll'))
$refArgs.Add("-r:" + (Join-Path $smapiInt 'Newtonsoft.Json.dll'))

$srcFiles = @(
    'ModConfig.cs',
    'IGenericModConfigMenuApi.cs',
    'ModCatalog.cs',
    'PendingApplyManager.cs',
    'ModManagerMenu.cs',
    'ModEntry.cs'
) | ForEach-Object { Join-Path $projectDir $_ }

$cscArgs = @(
    '-target:library',
    '-langversion:latest',
    '-nullable:disable',
    '-nostdlib+',
    '-noconfig',
    '-optimize+',
    "-out:$outDll"
) + $refArgs + $srcFiles

Write-Host "Compiling InGameModManager.dll..."
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "csc failed with exit code $LASTEXITCODE"
}

Write-Host "Compiled successfully: $outDll"

if (-not $NoDeploy) {
    $deployDir = Join-Path $sdvDir 'Mods\InGameModManager'
    New-Item -ItemType Directory -Force -Path $deployDir | Out-Null
    Copy-Item -Force $outDll (Join-Path $deployDir 'InGameModManager.dll')
    Copy-Item -Force (Join-Path $projectDir 'manifest.json') (Join-Path $deployDir 'manifest.json')
    Copy-Item -Force (Join-Path $projectDir 'apply_toggles.ps1') (Join-Path $deployDir 'apply_toggles.ps1')
    Write-Host "Deployed to: $deployDir"
}
