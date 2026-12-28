param(
    [string]$SshHost = "quang",
    [string]$RemoteDir = "/opt/gamedev-server"
)

$ErrorActionPreference = "Stop"
$serverDir = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "=== [1/3] Creating remote directory on $SshHost ===" -ForegroundColor Cyan
ssh $SshHost "sudo mkdir -p $RemoteDir/data $RemoteDir/patches/current && sudo chown -R ubuntu:ubuntu $RemoteDir"

Write-Host "=== [2/3] Uploading server files via scp ===" -ForegroundColor Cyan
$filesToCopy = @(
    "server.js",
    "ws_minimal.js",
    "generate_patch_manifest.js",
    "package.json",
    "gamedev-server.service",
    "setup_ubuntu.sh"
)
foreach ($f in $filesToCopy) {
    $src = Join-Path $serverDir $f
    scp $src "${SshHost}:${RemoteDir}/$f"
}

Write-Host "=== [3/3] Running Ubuntu setup & restarting service on port 80 ===" -ForegroundColor Cyan
ssh $SshHost "sed -i 's/\r$//' $RemoteDir/setup_ubuntu.sh $RemoteDir/gamedev-server.service && chmod +x $RemoteDir/setup_ubuntu.sh && $RemoteDir/setup_ubuntu.sh"
Write-Host "=== Deployment to $SshHost (https://mquang.expsolution.io) complete! ===" -ForegroundColor Green
