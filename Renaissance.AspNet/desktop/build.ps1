# Builds MedReach-Setup.exe. Meant for GitHub (see .github/workflows/desktop.yml), where no private settings files exist.
param([string]$Version = "0.0.1", [string]$Out = "$PSScriptRoot\..\..\artifacts\desktop")

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $Out "app"
$prereq = Join-Path $Out "prereq"
New-Item -ItemType Directory -Force $app, $prereq | Out-Null

function Invoke-Publish([string]$Project, [string]$Folder, [string[]]$More) {
    dotnet publish (Join-Path $root $Project) -c Release -o (Join-Path $app $Folder) -v q --nologo "-p:Version=$Version" "-p:AssemblyVersion=$Version" "-p:FileVersion=$Version" @More
    if ($LASTEXITCODE -ne 0) { throw "Publishing $Project failed." }
}

$shared = @("-r", "win-x64", "--self-contained", "false", "-p:AppHostDotNetSearch=AppRelative", "-p:AppHostRelativeDotNet=../runtime")
Invoke-Publish "desktop\MedReach.Desktop\MedReach.Desktop.csproj" "." @("-r", "win-x64", "--self-contained", "false")
Invoke-Publish "backend\Renaissance.Api\Renaissance.Api.csproj" "api" $shared
Invoke-Publish "frontend\Renaissance.Web\Renaissance.Web.csproj" "web" $shared

# "Lan" keeps the tablet app from being tied to the online server.
$field = Join-Path $Out "field-publish"
dotnet publish (Join-Path $root "frontend\MedReach.Field\MedReach.Field.csproj") -c Release -o $field -v q --nologo -p:PublishTrimmed=false -p:RunAOTCompilation=false -p:WasmApplicationEnvironmentName=Lan
if ($LASTEXITCODE -ne 0) { throw "Publishing the tablet app failed." }
New-Item -ItemType Directory -Force (Join-Path $app "field") | Out-Null
Copy-Item (Join-Path $field "wwwroot\*") (Join-Path $app "field") -Recurse -Force

# Settings that belong to one machine or to the online server must never be in the installer.
Get-ChildItem $app -Recurse -File | Where-Object { $_.Name -match '^appsettings\..*Local\.json$|^web\.config' -or ($_.Name -match '^appsettings\.(Production|Development)\.json$' -and $_.FullName -notmatch '\\field\\') } | Remove-Item -Force
Get-ChildItem $app -Recurse -Filter *.pdb | Remove-Item -Force

# One copy of .NET for the window, the API and the website.
$runtime = Join-Path $app "runtime"
$install = Join-Path $prereq "dotnet-install.ps1"
Invoke-WebRequest -UseBasicParsing https://dot.net/v1/dotnet-install.ps1 -OutFile $install
foreach ($kind in "windowsdesktop", "aspnetcore") {
    & $install -Channel 10.0 -Runtime $kind -InstallDir $runtime -NoPath
}
Remove-Item $install

$msi = Join-Path $prereq "SqlLocalDB.msi"
if (-not (Test-Path $msi)) {
    Invoke-WebRequest -UseBasicParsing "https://download.microsoft.com/download/3/8/d/38de7036-2433-4207-8eae-06e247e17b25/SqlLocalDB.msi" -OutFile $msi
}
$signature = Get-AuthenticodeSignature $msi
if ($signature.Status -ne "Valid" -or $signature.SignerCertificate.Subject -notmatch "O=Microsoft Corporation") { throw "The database installer is not signed by Microsoft." }

$compiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $compiler)) { throw "Inno Setup 6 is needed to build the installer." }
& $compiler /Qp "/DAppVersion=$Version" "/DSource=$((Resolve-Path $Out).Path)" "/O$Out" (Join-Path $PSScriptRoot "installer\MedReach.iss")
if ($LASTEXITCODE -ne 0) { throw "Building the installer failed." }

$setup = Join-Path $Out "MedReach-Setup.exe"
Set-Content (Join-Path $Out "version.txt") @($Version, (Get-FileHash $setup -Algorithm SHA256).Hash) -Encoding ascii
"{0:N0} MB" -f ((Get-Item $setup).Length / 1MB)
