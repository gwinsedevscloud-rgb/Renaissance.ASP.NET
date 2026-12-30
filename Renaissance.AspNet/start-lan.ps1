# Launch MedReach as an outreach LAN server (no internet needed).
# Binds API, Web and the Field PWA to all network interfaces so tablets and PCs on the same Wi-Fi can connect.
# Uses a local SQL Server Express database (see backend\Renaissance.Api\appsettings.Lan.json).
#
# Usage:
#   .\start-lan.ps1                      # start everything
#   .\start-lan.ps1 -Build               # build first
#   .\start-lan.ps1 -Outreach HIM2      # only for this outreach, when two outreach computers share a Wi-Fi
#   .\start-lan.ps1 -ConfigureFirewall   # also open ports 5121/5280/5281/5353 (run PowerShell as Administrator)

param(
    [switch]$Restart = $true,
    [switch]$Build,
    [switch]$ConfigureFirewall,
    [ValidatePattern('^[A-Za-z0-9-]{0,12}$')]
    [string]$Outreach = ""
)

$ErrorActionPreference = "Stop"

$Root = $PSScriptRoot
$ApiDir = Join-Path $Root "backend\Renaissance.Api"
$WebDir = Join-Path $Root "frontend\Renaissance.Web"
$FieldDir = Join-Path $Root "frontend\MedReach.Field"
$Ports = @{ Api = 5280; Web = 5281; Field = 5121 }

function Stop-PortListener {
    param([int]$Port)

    Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
        ForEach-Object {
            Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue
        }
}

function Get-LanIpAddress {
    $address = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
        Where-Object {
            $_.IPAddress -notlike "127.*" -and $_.IPAddress -notlike "169.254.*" -and
            ($_.IPAddress -like "192.168.*" -or $_.IPAddress -like "10.*" -or $_.IPAddress -match '^172\.(1[6-9]|2\d|3[01])\.')
        } |
        Sort-Object InterfaceMetric |
        Select-Object -ExpandProperty IPAddress -First 1

    if ($address) { return $address }
    return "127.0.0.1"
}

function Start-LanWindow {
    param(
        [string]$Title,
        [string]$WorkingDirectory,
        [string]$Command
    )

    Start-Process powershell.exe -WorkingDirectory $WorkingDirectory -ArgumentList @(
        "-NoExit",
        "-Command",
        "`$Host.UI.RawUI.WindowTitle = '$Title'; $Command"
    ) | Out-Null
}

function Ensure-LanJwtKey {
    # Each LAN server signs logins with its own random key, kept out of git.
    $localSettings = Join-Path $ApiDir "appsettings.Lan.Local.json"
    if (Test-Path $localSettings) { return }

    $bytes = New-Object byte[] 48
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $settings = @{ Jwt = @{ Key = [Convert]::ToBase64String($bytes) } }
    $settings | ConvertTo-Json -Depth 3 | Set-Content -Path $localSettings -Encoding utf8
    Write-Host "Created $localSettings with a new signing key."
}

function Assert-SqlExpress {
    $service = Get-Service -Name 'MSSQL$SQLEXPRESS' -ErrorAction SilentlyContinue
    if (-not $service) {
        throw "SQL Server Express (instance SQLEXPRESS) is not installed. Install it, or change the connection string in appsettings.Lan.Local.json."
    }
    if ($service.Status -ne 'Running') {
        Write-Host "Starting SQL Server Express..."
        Start-Service -Name 'MSSQL$SQLEXPRESS'
    }
}

function Open-FirewallPorts {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $isAdmin) {
        throw "-ConfigureFirewall needs PowerShell running as Administrator."
    }

    foreach ($entry in $Ports.GetEnumerator()) {
        $name = "MedReach LAN $($entry.Key) ($($entry.Value))"
        if (-not (Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue)) {
            New-NetFirewallRule -DisplayName $name -Direction Inbound -Protocol TCP -LocalPort $entry.Value `
                -Action Allow -Profile Private, Domain | Out-Null
            Write-Host "Opened firewall port $($entry.Value) for $($entry.Key)."
        }
    }

    # Lets tablets find this computer by name (medreach.local).
    $name = "MedReach LAN Discovery (5353)"
    if (-not (Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -DisplayName $name -Direction Inbound -Protocol UDP -LocalPort 5353 `
            -Action Allow -Profile Private, Domain | Out-Null
        Write-Host "Opened firewall port 5353 so tablets can find this computer."
    }
}

foreach ($dir in @($ApiDir, $WebDir, $FieldDir)) {
    if (-not (Test-Path $dir)) { throw "Project not found: $dir" }
}

if ($ConfigureFirewall) { Open-FirewallPorts }
Assert-SqlExpress
Ensure-LanJwtKey

if ($Build) {
    Write-Host "Building solution..."
    Push-Location $Root
    try {
        dotnet build
        if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }
    }
    finally {
        Pop-Location
    }
}

if ($Restart) {
    Write-Host "Stopping existing listeners on ports $($Ports.Api), $($Ports.Web) and $($Ports.Field)..."
    $Ports.Values | ForEach-Object { Stop-PortListener $_ }
    Start-Sleep -Seconds 1
}

$lanIp = Get-LanIpAddress

Write-Host "Starting MedReach API (LAN)..."
Start-LanWindow -Title "MedReach API (LAN)" -WorkingDirectory $ApiDir -Command "`$env:Deployment__OutreachCode = '$Outreach'; dotnet run --launch-profile lan"

Write-Host "Waiting for API to start..."
Start-Sleep -Seconds 4

Write-Host "Starting MedReach Web (LAN)..."
Start-LanWindow -Title "MedReach Web (LAN)" -WorkingDirectory $WebDir -Command "dotnet run --launch-profile lan"

Write-Host "Starting MedReach Field PWA (LAN)..."
Start-LanWindow -Title "MedReach Field (LAN)" -WorkingDirectory $FieldDir -Command "dotnet run --launch-profile lan"

Write-Host ""
Write-Host "MedReach is running as a LAN server (local database, no internet needed)."
Write-Host ""
Write-Host "  Tablets on the same Wi-Fi:"
Write-Host "    Field:  http://medreach.local:$($Ports.Field)   (or http://${lanIp}:$($Ports.Field))"
Write-Host "    Staff sign in with their outreach code, like amina@HIM2. The tablet finds the computer with that code."
Write-Host "  Other computers:"
Write-Host "    Web:    http://medreach.local:$($Ports.Web)   (or http://${lanIp}:$($Ports.Web))"
Write-Host ""
Write-Host "The first start creates the MedReachLan database; allow a minute before signing in."
if (-not $ConfigureFirewall) {
    Write-Host "If tablets cannot connect, rerun as Administrator with -ConfigureFirewall."
}
Write-Host ""
Write-Host "Default login: admin / Admin@123"
Write-Host "Close the API, Web and Field windows to stop the server."
