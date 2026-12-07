# One-time setup: install a GitHub Actions self-hosted runner on the MedReach IIS server.
# Run in elevated PowerShell on that machine (RDP).
#
# After this, every push to main that builds MedReach also deploys to IIS
# (workflow job "deploy", label medreach-iis).
#
# Example:
#   Set-ExecutionPolicy Bypass -Scope Process -Force
#   .\Register-MedReachRunner.ps1
#   .\Register-MedReachRunner.ps1 -Repo "gwinsedevscloud-rgb/Renaissance.ASP.NET" -Token "AAAA..."

param(
    [string]$Repo = "gwinsedevscloud-rgb/Renaissance.ASP.NET",
    [string]$RunnerDir = "C:\actions-runner",
    [string]$Labels = "medreach-iis",
    [string]$Token = "",
    [string]$RunnerVersion = "2.338.2"
)

$ErrorActionPreference = "Stop"

function Assert-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $p = New-Object Security.Principal.WindowsPrincipal($id)
    if (-not $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Run this script as Administrator."
    }
}

Assert-Admin

if (-not $Token) {
    Write-Host ""
    Write-Host "Create a registration token (expires in about 1 hour):"
    Write-Host "  1. Open https://github.com/$Repo/settings/actions/runners/new"
    Write-Host "  2. Or from a machine with gh:  gh api -X POST repos/$Repo/actions/runners/registration-token --jq .token"
    Write-Host ""
    $Token = Read-Host "Paste the registration token"
    if (-not $Token) { throw "Token is required." }
}

if (Test-Path (Join-Path $RunnerDir ".runner")) {
    Write-Host "Runner already configured in $RunnerDir"
    Write-Host "Start / check the Windows service 'actions.runner.*' if jobs stay queued."
    exit 0
}

New-Item -ItemType Directory -Force -Path $RunnerDir | Out-Null
Set-Location $RunnerDir

$zipName = "actions-runner-win-x64-$RunnerVersion.zip"
$zipUrl = "https://github.com/actions/runner/releases/download/v$RunnerVersion/$zipName"
$zipPath = Join-Path $RunnerDir $zipName

if (-not (Test-Path (Join-Path $RunnerDir "config.cmd"))) {
    Write-Host "Downloading GitHub Actions runner $RunnerVersion ..."
    Invoke-WebRequest -Uri $zipUrl -OutFile $zipPath -UseBasicParsing
    Expand-Archive -Path $zipPath -DestinationPath $RunnerDir -Force
    Remove-Item $zipPath -Force -ErrorAction SilentlyContinue
}

# Use the elevating admin account (not SYSTEM). SYSTEM often cannot stop/start IIS sites.
$logonAccount = [Security.Principal.WindowsIdentity]::GetCurrent().Name
Write-Host "Configuring runner for https://github.com/$Repo (labels: $Labels)"
Write-Host "Windows service will log on as: $logonAccount"
$logonPassword = Read-Host "Password for $logonAccount (needed for the runner Windows service)" -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($logonPassword)
try {
    $plainPassword = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}

& .\config.cmd --unattended `
    --url "https://github.com/$Repo" `
    --token $Token `
    --name "$env:COMPUTERNAME-medreach" `
    --labels $Labels `
    --work "_work" `
    --runasservice `
    --windowslogonaccount $logonAccount `
    --windowslogonpassword $plainPassword

$plainPassword = $null
if ($LASTEXITCODE -ne 0) {
    throw "config.cmd failed with exit code $LASTEXITCODE"
}

Write-Host "Starting runner service..."
& .\run.cmd --startuptype service 2>$null
Get-Service "actions.runner.*" -ErrorAction SilentlyContinue | ForEach-Object {
    if ($_.Status -ne "Running") {
        Start-Service $_.Name
    }
    Write-Host ("Service {0}: {1}" -f $_.Name, (Get-Service $_.Name).Status)
}

Write-Host ""
Write-Host "Done. Confirm the runner is Idle at:"
Write-Host "  https://github.com/$Repo/settings/actions/runners"
Write-Host "Next push to main that touches Renaissance.AspNet will build, then deploy on this machine."
Write-Host "Optional: set machine env MEDREACH_SITE_PATH if the site is not under C:\inetpub\wwwroot\MedReach"
