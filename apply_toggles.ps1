param(
    [Parameter(Mandatory = $true)]
    [string]$PendingFile
)

$ErrorActionPreference = 'Continue'

function Write-ApplyLog {
    param([string]$LogPath, [string]$Message)
    try {
        $ts = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
        [System.IO.File]::AppendAllText($LogPath, "[$ts] $Message`r`n", [System.Text.UTF8Encoding]::new($false))
    } catch { }
}

if (-not (Test-Path -LiteralPath $PendingFile)) {
    exit 0
}

$scriptDir = Split-Path -Parent $PendingFile
$logPath = Join-Path $scriptDir 'last_apply.log'

try {
    $initialRaw = [System.IO.File]::ReadAllText($PendingFile, [System.Text.Encoding]::UTF8)
    $initialCfg = $initialRaw | ConvertFrom-Json
    $targetPid = [int]$initialCfg.smapiPid
} catch {
    Write-ApplyLog $logPath "Failed to parse initial pending file: $_"
    exit 1
}

if ($targetPid -gt 0) {
    try {
        Wait-Process -Id $targetPid -ErrorAction SilentlyContinue
    } catch { }
}

# Wait briefly for Windows to release all .dll file handles
Start-Sleep -Milliseconds 800

if (-not (Test-Path -LiteralPath $PendingFile)) {
    exit 0
}

try {
    $raw = [System.IO.File]::ReadAllText($PendingFile, [System.Text.Encoding]::UTF8)
    $cfg = $raw | ConvertFrom-Json
} catch {
    Write-ApplyLog $logPath "Failed to parse latest pending file: $_"
    exit 1
}

$modsDir = [string]$cfg.modsDir
$ops = @()
if ($null -ne $cfg.operations) {
    $ops = @($cfg.operations)
}

if ($ops.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace($modsDir)) {
    Write-ApplyLog $logPath "=== Applying $($ops.Count) mod toggle operation(s) ==="
    foreach ($op in $ops) {
        $fromName = [string]$op.from
        $toName = [string]$op.to
        if ([string]::IsNullOrWhiteSpace($fromName) -or [string]::IsNullOrWhiteSpace($toName)) {
            continue
        }
        if ($fromName -eq $toName) {
            continue
        }

        $srcPath = Join-Path $modsDir $fromName
        $dstPath = Join-Path $modsDir $toName

        if (-not (Test-Path -LiteralPath $srcPath)) {
            Write-ApplyLog $logPath "SKIP: source missing -> $srcPath"
            continue
        }
        if (Test-Path -LiteralPath $dstPath) {
            Write-ApplyLog $logPath "SKIP: destination already exists -> $dstPath"
            continue
        }

        $moved = $false
        for ($attempt = 1; $attempt -le 10; $attempt++) {
            try {
                [System.IO.Directory]::Move($srcPath, $dstPath)
                Write-ApplyLog $logPath "OK: $fromName -> $toName"
                $moved = $true
                break
            } catch {
                if ($attempt -eq 10) {
                    Write-ApplyLog $logPath "FAIL: $fromName -> $toName ($($_.Exception.Message))"
                } else {
                    Start-Sleep -Milliseconds 500
                }
            }
        }
    }
}

try {
    Remove-Item -LiteralPath $PendingFile -Force -ErrorAction SilentlyContinue
} catch { }

if ($cfg.relaunch -eq $true) {
    if ($cfg.relaunchViaSteam -eq $true) {
        Start-Sleep -Milliseconds 2500
        Write-ApplyLog $logPath "Relaunching via Steam: steam://rungameid/413150"
        Start-Process 'steam://rungameid/413150'
    } else {
        $smapiExe = [string]$cfg.smapiExe
        $gameDir = [string]$cfg.gameDir
        if (Test-Path -LiteralPath $smapiExe) {
            Start-Sleep -Milliseconds 1000
            Write-ApplyLog $logPath "Relaunching directly: $smapiExe"
            Start-Process -FilePath $smapiExe -WorkingDirectory $gameDir
        }
    }
}
