param(
    [string]$SshHost = "lily",
    [string]$RemoteDir = "/opt/gamedev-server"
)

$ErrorActionPreference = "Stop"
$serverDir = Split-Path -Parent $MyInvocation.MyCommand.Path

function Invoke-Checked {
    param([scriptblock]$Cmd, [string]$Label)
    & $Cmd
    if ($LASTEXITCODE -ne 0) {
        throw "Step failed ($Label) with exit code $LASTEXITCODE"
    }
}

Write-Host "=== [1/3] Creating remote directories on $SshHost ===" -ForegroundColor Cyan
Invoke-Checked -Label "mkdir" -Cmd {
    ssh $SshHost "sudo mkdir -p $RemoteDir/data $RemoteDir/patches/current $RemoteDir/public/assets $RemoteDir/downloads && sudo chown -R ubuntu:ubuntu $RemoteDir"
}

Write-Host "=== [2/3] Streaming server code, scripts & HTML portal (public/) via tar over SSH ===" -ForegroundColor Cyan
Push-Location $serverDir
try {
    $items = @(
        "server.js",
        "ws_minimal.js",
        "generate_patch_manifest.js",
        "package.json",
        "gamedev-server.service",
        "setup_ubuntu.sh",
        "build_download_zips.sh",
        "public"
    )
    cmd /c "tar -czf - $($items -join ' ') | ssh $SshHost `"tar -xzf - -C $RemoteDir`""
    if ($LASTEXITCODE -ne 0) {
        throw "tar-over-ssh upload failed with exit code $LASTEXITCODE"
    }
} finally {
    Pop-Location
}

$setupExe = Join-Path (Split-Path -Parent $serverDir) "installer\WutheringImpact-Setup.exe"
if (Test-Path $setupExe) {
    Write-Host "=== [2.5/3] Uploading single-file WutheringImpact-Setup.exe to $RemoteDir/downloads/ ===" -ForegroundColor Cyan
    Push-Location (Split-Path -Parent $setupExe)
    try {
        cmd /c "tar -cf - WutheringImpact-Setup.exe | ssh $SshHost `"tar -xf - -C $RemoteDir/downloads`""
        if ($LASTEXITCODE -ne 0) {
            throw "WutheringImpact-Setup.exe upload failed with exit code $LASTEXITCODE"
        }
    } finally {
        Pop-Location
    }
}

Write-Host "=== [3/3] Running Ubuntu setup & starting service on port 80 ===" -ForegroundColor Cyan
Invoke-Checked -Label "setup_ubuntu" -Cmd {
    ssh $SshHost "sed -i 's/\r$//' $RemoteDir/setup_ubuntu.sh $RemoteDir/build_download_zips.sh $RemoteDir/gamedev-server.service && chmod +x $RemoteDir/setup_ubuntu.sh $RemoteDir/build_download_zips.sh && $RemoteDir/setup_ubuntu.sh"
}

Write-Host "=== Deployment to $SshHost (https://long9boy.expsolution.io) complete! ===" -ForegroundColor Green
