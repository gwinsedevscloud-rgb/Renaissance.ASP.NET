# Install / update MedReach on the IIS server from the GitHub release "iis-latest".
# Run in elevated PowerShell on the Windows Server (RDP).
#
# Example:
#   Set-ExecutionPolicy Bypass -Scope Process -Force
#   .\Install-MedReachFromGitHub.ps1
#   .\Install-MedReachFromGitHub.ps1 -Repo "gwinsedevscloud-rgb/Renaissance.ASP.NET" -SitePath "C:\inetpub\MedReach"
#   .\Install-MedReachFromGitHub.ps1 -RotateJwtKey     # issue a new login signing key (everyone signs in again)
#
# Server secrets (database connection string, JWT key) are kept in <SitePath>\config\api-secrets.json,
# readable by Administrators only, together with the mailbox that sends staff their sign-in details, and injected into the API's web.config on every deploy.

param(
    [string]$Repo = "gwinsedevscloud-rgb/Renaissance.ASP.NET",
    [string]$Tag = "iis-latest",
    # Prefer wwwroot when that install already exists (common on this server).
    [string]$SitePath = "",
    [string]$SiteName = "MedReach",
    [string]$HostName = "medreach.ecews.org",
    [string]$JwtKey = "",
    # Local package from Actions (skip GitHub download). Zip file or extracted folder.
    [string]$ZipPath = "",
    [string]$PackageDir = "",
    [switch]$RotateJwtKey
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

if (-not $SitePath) {
    if (Test-Path "C:\inetpub\wwwroot\MedReach\api") {
        $SitePath = "C:\inetpub\wwwroot\MedReach"
    } elseif (Test-Path "C:\inetpub\MedReach\api") {
        $SitePath = "C:\inetpub\MedReach"
    } else {
        $SitePath = "C:\inetpub\wwwroot\MedReach"
    }
}
Write-Host "Site path: $SitePath"

function New-RandomKey {
    $bytes = New-Object byte[] 48
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    return [Convert]::ToBase64String($bytes)
}

function Get-DeployedApiSecrets([string]$ApiRoot) {
    # Recover secrets from an existing install (older releases shipped them in appsettings / web.config).
    $found = @{ ConnectionString = ""; JwtKey = "" }
    $prodJson = Join-Path $ApiRoot "appsettings.Production.json"
    if (Test-Path $prodJson) {
        $json = Get-Content $prodJson -Raw | ConvertFrom-Json
        if ($json.ConnectionStrings.DefaultConnection) { $found.ConnectionString = $json.ConnectionStrings.DefaultConnection }
        if ($json.Jwt.Key) { $found.JwtKey = $json.Jwt.Key }
    }
    $webConfig = Join-Path $ApiRoot "web.config"
    if (Test-Path $webConfig) {
        [xml]$xml = Get-Content $webConfig
        foreach ($node in $xml.SelectNodes("//aspNetCore/environmentVariables/environmentVariable")) {
            if ($node.name -eq "ConnectionStrings__DefaultConnection" -and $node.value) { $found.ConnectionString = $node.value }
            if ($node.name -eq "RENAISSANCE_JWT_KEY" -and $node.value) { $found.JwtKey = $node.value }
        }
    }
    return $found
}

function Get-ServerSecrets([string]$ApiRoot) {
    $configDir = Join-Path $SitePath "config"
    $secretsFile = Join-Path $configDir "api-secrets.json"
    $secrets = @{ ConnectionString = ""; JwtKey = "" }
    $mail = @{ EmailUserName = ""; EmailPassword = "" }

    if (Test-Path $secretsFile) {
        $stored = Get-Content $secretsFile -Raw | ConvertFrom-Json
        $secrets.ConnectionString = [string]$stored.ConnectionString
        $secrets.JwtKey = [string]$stored.JwtKey
        $mail.EmailUserName = [string]$stored.EmailUserName
        $mail.EmailPassword = [string]$stored.EmailPassword
    } else {
        $secrets = Get-DeployedApiSecrets $ApiRoot
    }

    # GitHub Actions passes these from the repository's encrypted secrets, when they are set there.
    if ($env:MEDREACH_EMAIL_USER -and $env:MEDREACH_EMAIL_PASSWORD) {
        $mail.EmailUserName = $env:MEDREACH_EMAIL_USER
        $mail.EmailPassword = $env:MEDREACH_EMAIL_PASSWORD
    }
    $secrets.EmailUserName = $mail.EmailUserName
    $secrets.EmailPassword = $mail.EmailPassword

    if ($JwtKey) { $secrets.JwtKey = $JwtKey }
    if ($RotateJwtKey -or -not $secrets.JwtKey) {
        Write-Host "Generating a new JWT signing key (users will need to sign in again)."
        $secrets.JwtKey = New-RandomKey
    }
    if (-not $secrets.ConnectionString) {
        throw "No database connection string found. Create $secretsFile with {""ConnectionString"": ""..."", ""JwtKey"": """"} and rerun."
    }

    New-Item -ItemType Directory -Force -Path $configDir | Out-Null
    [pscustomobject]$secrets | ConvertTo-Json | Set-Content -Path $secretsFile -Encoding utf8
    icacls $secretsFile /inheritance:r /grant:r "*S-1-5-32-544:F" "*S-1-5-18:F" | Out-Null
    Write-Host "Server secrets: $secretsFile (Administrators only)"
    return $secrets
}

$serverSecrets = Get-ServerSecrets (Join-Path $SitePath "api")

$temp = $null
$cleanupTemp = $false
if ($PackageDir) {
    if (-not (Test-Path $PackageDir)) { throw "PackageDir not found: $PackageDir" }
    $temp = (Resolve-Path $PackageDir).Path
    Write-Host "Using local package folder $temp"
} elseif ($ZipPath) {
    if (-not (Test-Path $ZipPath)) { throw "ZipPath not found: $ZipPath" }
    $temp = Join-Path $env:TEMP "MedReach-IIS-$(Get-Date -Format 'yyyyMMddHHmmss')"
    New-Item -ItemType Directory -Path $temp -Force | Out-Null
    $cleanupTemp = $true
    Write-Host "Expanding local package $ZipPath ..."
    Expand-Archive -Path $ZipPath -DestinationPath $temp -Force
} else {
    Write-Host "Downloading release $Tag from $Repo ..."
    $api = "https://api.github.com/repos/$Repo/releases/tags/$Tag"
    $release = Invoke-RestMethod -Uri $api -Headers @{ "User-Agent" = "MedReach-IIS-Installer" }
    $asset = $release.assets | Where-Object { $_.name -match "\.zip$" } | Select-Object -First 1
    if (-not $asset) { throw "No zip asset found on release $Tag." }

    $temp = Join-Path $env:TEMP "MedReach-IIS-$(Get-Date -Format 'yyyyMMddHHmmss')"
    New-Item -ItemType Directory -Path $temp -Force | Out-Null
    $cleanupTemp = $true
    $zip = Join-Path $temp "MedReach-IIS.zip"
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zip -UseBasicParsing
    Expand-Archive -Path $zip -DestinationPath $temp -Force
}

$apiSrc = Join-Path $temp "api"
$webSrc = Join-Path $temp "web"
$fieldSrc = Join-Path $temp "field"
if (-not (Test-Path $apiSrc) -or -not (Test-Path $webSrc)) {
    throw "Package must contain api/ and web/ folders (looked in $temp)."
}

Import-Module WebAdministration -ErrorAction Stop

# Ensure IIS features exist (best-effort)
try {
    Install-WindowsFeature Web-Server, Web-Asp-Net45, Web-Mgmt-Console -ErrorAction SilentlyContinue | Out-Null
} catch { }

$webPath = Join-Path $SitePath "web"
$apiPath = Join-Path $SitePath "api"
$fieldPath = Join-Path $SitePath "field"
New-Item -ItemType Directory -Force -Path $webPath, $apiPath | Out-Null
if (Test-Path $fieldSrc) {
    New-Item -ItemType Directory -Force -Path $fieldPath | Out-Null
}

# Earlier failed iisreset attempts can leave WAS/W3SVC stopped.
foreach ($svcName in @("WAS", "W3SVC")) {
    try {
        $svc = Get-Service -Name $svcName -ErrorAction Stop
        if ($svc.Status -ne "Running") {
            Write-Host "Starting Windows service $svcName ..."
            Start-Service -Name $svcName -ErrorAction Stop
            $svc.WaitForStatus("Running", [TimeSpan]::FromSeconds(60))
        }
    } catch {
        Write-Warning "Could not start ${svcName}: $($_.Exception.Message)"
    }
}

$appcmd = Join-Path $env:windir "System32\inetsrv\appcmd.exe"
function Invoke-AppCmd([string[]]$AppCmdArgs) {
    if (-not (Test-Path $appcmd)) { return 1 }
    $output = & $appcmd @AppCmdArgs 2>&1
    $code = $LASTEXITCODE
    cmd /c "exit 0" | Out-Null
    if ($output) { Write-Host ($output | Out-String).Trim() }
    return $code
}

Write-Host "Stopping site/app pools if present..."
# Prefer appcmd; WebAdministration Stop-* throws terminating Access Denied under some runner accounts.
[void](Invoke-AppCmd @("stop", "site", "/site.name:$SiteName"))
[void](Invoke-AppCmd @("stop", "apppool", "/apppool.name:$SiteName"))
[void](Invoke-AppCmd @("stop", "apppool", "/apppool.name:$SiteName-api"))
[void](Invoke-AppCmd @("stop", "apppool", "/apppool.name:$SiteName-field"))
Start-Sleep -Seconds 2

Write-Host "Copying published files to $SitePath ..."
robocopy $webSrc $webPath /MIR /NFL /NDL /NJH /NJS /nc /ns /np | Out-Null
robocopy $apiSrc $apiPath /MIR /XD App_Data /NFL /NDL /NJH /NJS /nc /ns /np | Out-Null
if (Test-Path $fieldSrc) {
    robocopy $fieldSrc $fieldPath /MIR /NFL /NDL /NJH /NJS /nc /ns /np | Out-Null
}
function Ensure-AppPool([string]$Name) {
    $list = & $appcmd list apppool /text:name 2>$null
    cmd /c "exit 0" | Out-Null
    if ($list -notmatch "(?m)^$([regex]::Escape($Name))$") {
        [void](Invoke-AppCmd @("add", "apppool", "/name:$Name", "/managedRuntimeVersion:", "/managedPipelineMode:Integrated"))
    }
    try {
        Set-ItemProperty "IIS:\AppPools\$Name" -Name managedRuntimeVersion -Value "" -ErrorAction Stop
        Set-ItemProperty "IIS:\AppPools\$Name" -Name startMode -Value AlwaysRunning -ErrorAction Stop
    } catch {
        Write-Warning "Could not set app pool properties for ${Name}: $($_.Exception.Message)"
    }
}

Ensure-AppPool $SiteName
Ensure-AppPool "$SiteName-api"
if (Test-Path $fieldSrc) {
    Ensure-AppPool "$SiteName-field"
}

# Environment variables for ASP.NET Core
function Set-PoolEnv([string]$PoolName, [hashtable]$Vars) {
    $envPath = "IIS:\AppPools\$PoolName"
    $existing = Get-ItemProperty $envPath -Name environmentVariables -ErrorAction SilentlyContinue
    # Prefer web.config env via applicationHost is complex; write to web.config instead below.
}

function Ensure-AspNetCoreEnv([string]$AppRoot, [hashtable]$Vars) {
    $webConfig = Join-Path $AppRoot "web.config"
    if (-not (Test-Path $webConfig)) {
        Write-Warning "web.config missing in $AppRoot"
        return
    }
    [xml]$xml = Get-Content $webConfig
    $aspNet = $xml.configuration.location.'system.webServer'.aspNetCore
    if (-not $aspNet) {
        $aspNet = $xml.SelectSingleNode("//aspNetCore")
    }
    if (-not $aspNet) {
        Write-Warning "aspNetCore node not found in $webConfig"
        return
    }
    $envVars = $aspNet.environmentVariables
    if (-not $envVars) {
        $envVars = $xml.CreateElement("environmentVariables")
        [void]$aspNet.AppendChild($envVars)
    }
    foreach ($key in $Vars.Keys) {
        $node = $envVars.environmentVariable | Where-Object { $_.name -eq $key } | Select-Object -First 1
        if (-not $node) {
            $node = $xml.CreateElement("environmentVariable")
            $node.SetAttribute("name", $key)
            [void]$envVars.AppendChild($node)
        }
        $node.SetAttribute("value", [string]$Vars[$key])
    }
    $xml.Save($webConfig)
}

Ensure-AspNetCoreEnv $webPath @{
    ASPNETCORE_ENVIRONMENT = "Production"
}
Ensure-AspNetCoreEnv $apiPath @{
    ASPNETCORE_ENVIRONMENT              = "Production"
    RENAISSANCE_JWT_KEY                 = $serverSecrets.JwtKey
    ConnectionStrings__DefaultConnection = $serverSecrets.ConnectionString
}
if ($serverSecrets.EmailUserName -and $serverSecrets.EmailPassword) {
    Ensure-AspNetCoreEnv $apiPath @{
        Email__UserName = $serverSecrets.EmailUserName
        Email__From     = $serverSecrets.EmailUserName
        Email__Password = $serverSecrets.EmailPassword
    }
} else {
    Write-Host "No email account is set, so staff are not emailed their sign-in details."
}

try {
    if (-not (Get-Website -Name $SiteName -ErrorAction SilentlyContinue)) {
        New-Website -Name $SiteName -PhysicalPath $webPath -ApplicationPool $SiteName -Port 80 -HostHeader $HostName | Out-Null
    } else {
        Set-ItemProperty "IIS:\Sites\$SiteName" -Name physicalPath -Value $webPath -ErrorAction Stop
        Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationPool -Value $SiteName -ErrorAction Stop
    }

    $apiApp = Get-WebApplication -Site $SiteName -Name "api" -ErrorAction SilentlyContinue
    if (-not $apiApp) {
        New-WebApplication -Site $SiteName -Name "api" -PhysicalPath $apiPath -ApplicationPool "$SiteName-api" | Out-Null
    } else {
        Set-ItemProperty "IIS:\Sites\$SiteName\api" -Name physicalPath -Value $apiPath -ErrorAction Stop
        Set-ItemProperty "IIS:\Sites\$SiteName\api" -Name applicationPool -Value "$SiteName-api" -ErrorAction Stop
    }

    if (Test-Path $fieldSrc) {
        $fieldApp = Get-WebApplication -Site $SiteName -Name "field" -ErrorAction SilentlyContinue
        if (-not $fieldApp) {
            New-WebApplication -Site $SiteName -Name "field" -PhysicalPath $fieldPath -ApplicationPool "$SiteName-field" | Out-Null
        } else {
            Set-ItemProperty "IIS:\Sites\$SiteName\field" -Name physicalPath -Value $fieldPath -ErrorAction Stop
            Set-ItemProperty "IIS:\Sites\$SiteName\field" -Name applicationPool -Value "$SiteName-field" -ErrorAction Stop
        }
    }
} catch {
    Write-Warning "IIS site/application update warning: $($_.Exception.Message)"
}

# Permissions for App_Data
$appData = Join-Path $apiPath "App_Data"
New-Item -ItemType Directory -Force -Path $appData | Out-Null
icacls $appData /grant "IIS AppPool\${SiteName}-api:(OI)(CI)M" | Out-Null

[void](Invoke-AppCmd @("start", "apppool", "/apppool.name:$SiteName"))
[void](Invoke-AppCmd @("start", "apppool", "/apppool.name:$SiteName-api"))
if (Test-Path $fieldSrc) {
    [void](Invoke-AppCmd @("start", "apppool", "/apppool.name:$SiteName-field"))
}
[void](Invoke-AppCmd @("start", "site", "/site.name:$SiteName"))

Write-Host ""
Write-Host "MedReach deployed to $SitePath"
Write-Host "  Web:   http://$HostName/  (add HTTPS binding in IIS Manager if not present)"
Write-Host "  API:   http://$HostName/api/"
if (Test-Path $fieldSrc) {
    Write-Host "  Field: http://$HostName/field/"
}
Write-Host "Ensure .NET 10 ASP.NET Core Hosting Bundle is installed, then run: iisreset"
Write-Host "Database is not modified by this script."

if ($cleanupTemp -and $temp -and (Test-Path $temp)) {
    Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
}
