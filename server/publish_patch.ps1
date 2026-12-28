param(
    [Parameter(Mandatory=$true)]
    [string]$BuildDir,
    [string]$Version = "",
    [string]$ReleaseNotes = "Cap nhat noi dung game moi nhat.",
    [switch]$WadOnly,
    [switch]$SkipZip,
    [string]$SshHost = "lily",
    [string]$ServerUrl = "https://long9boy.expsolution.io",
    [string]$RemotePatchDir = "/opt/gamedev-server/patches/current",
    [string]$AdminToken = "gamedev-patch-admin"
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path $BuildDir)) {
    throw "BuildDir does not exist: $BuildDir"
}

function Invoke-Checked {
    param([scriptblock]$Cmd, [string]$Label)
    & $Cmd
    if ($LASTEXITCODE -ne 0) {
        throw "Step failed ($Label) with exit code $LASTEXITCODE"
    }
}

Write-Host "=== Publishing LoL-Style Patch & Game Data to $SshHost ($ServerUrl) ===" -ForegroundColor Cyan
Invoke-Checked -Label "remote-mkdir" -Cmd {
    ssh $SshHost "mkdir -p $RemotePatchDir/DATA/FINAL"
}

if ($WadOnly) {
    $wadSrc = Join-Path $BuildDir "DATA\FINAL"
    if (-not (Test-Path $wadSrc)) {
        throw "DATA\FINAL not found in $BuildDir"
    }
    Write-Host "Streaming DATA/FINAL (.wad packages + wad_manifest.json) over SSH..." -ForegroundColor Yellow
    Push-Location $wadSrc
    try {
        # .wad files are already LZ4-compressed, so raw tar stream maximizes throughput
        cmd /c "tar -cf - . | ssh $SshHost `"tar -xf - -C $RemotePatchDir/DATA/FINAL`""
        if ($LASTEXITCODE -ne 0) { throw "WAD upload failed ($LASTEXITCODE)" }
    } finally {
        Pop-Location
    }
} else {
    Write-Host "Streaming full build (Client + DATA/FINAL) over SSH..." -ForegroundColor Yellow
    $items = Get-ChildItem -Path $BuildDir | Where-Object {
        $_.Name -notin @("server_config.json", "local_patch_state.json", "_PendingUpdate", "_PatchTemp", "README.md") -and
        $_.Name -notlike "*_BurstDebugInformation_DoNotShip" -and
        $_.Name -notlike "*_BackUpThisFolder_ButDontShipItWithYourGame"
    } | ForEach-Object { "`"$($_.Name)`"" }

    if ($items.Count -eq 0) {
        throw "No publishable files found in $BuildDir"
    }

    Push-Location $BuildDir
    try {
        # Raw tar stream: fast for both .dll and already-LZ4-compressed .wad files
        cmd /c "tar -cf - $($items -join ' ') | ssh $SshHost `"tar -xf - -C $RemotePatchDir`""
        if ($LASTEXITCODE -ne 0) { throw "Full build upload failed ($LASTEXITCODE)" }
    } finally {
        Pop-Location
    }
}

Write-Host "Regenerating patch_manifest.json & reloading live server..." -ForegroundColor Cyan
$verB64 = [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes($Version))
$notesB64 = [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes($ReleaseNotes))
$tokenB64 = [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes($AdminToken))
$urlB64 = [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes($ServerUrl))
$skipZipFlag = if ($SkipZip) { "1" } else { "0" }

$remoteBash = @"
set -euo pipefail
VER="`$(printf '%s' '$verB64' | base64 -d)"
NOTES="`$(printf '%s' '$notesB64' | base64 -d)"
TOKEN="`$(printf '%s' '$tokenB64' | base64 -d)"
SURL="`$(printf '%s' '$urlB64' | base64 -d)"
if [ -n "`$VER" ]; then
  node /opt/gamedev-server/generate_patch_manifest.js --version "`$VER" --notes "`$NOTES"
else
  node /opt/gamedev-server/generate_patch_manifest.js --notes "`$NOTES"
fi
curl -fsS -X POST -H "X-Admin-Token: `$TOKEN" -H 'Content-Type: application/json' -d '{}' http://127.0.0.1/api/patch/reload
echo ""
if [ "$skipZipFlag" = "0" ]; then
  SERVER_URL="`$SURL" /opt/gamedev-server/build_download_zips.sh "`$VER"
fi
"@
$remoteBash = $remoteBash -replace "`r`n", "`n"
$remoteBash | ssh $SshHost "bash -s"
if ($LASTEXITCODE -ne 0) {
    throw "Step failed (manifest-reload / build-zips) with exit code $LASTEXITCODE"
}

Write-Host "=== Patch & Download Portal published at $ServerUrl! ===" -ForegroundColor Green
