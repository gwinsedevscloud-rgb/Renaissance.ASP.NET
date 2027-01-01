# Installs the finished MedReach-Setup.exe on a clean Windows and uses it like an outreach would, against a pretend online server.
# For GitHub only: it installs, starts, stops and removes MedReach on the machine it runs on.
param([Parameter(Mandatory)][string]$Setup, [string]$Pictures = $PWD)

$ErrorActionPreference = "Stop"
if (-not $env:GITHUB_ACTIONS) { throw "This test installs and removes MedReach. It only runs on GitHub." }

$script:Failed = 0
function Check([string]$What, [bool]$Ok, $More = "") { if ($Ok) { "ok    $What" } else { $script:Failed++; "FAIL  $What  $More" } }
function Call([string]$Base, [string]$Method, [string]$Path, $Body = $null, [string]$Token = "") {
    $with = @{ Uri = "$Base/$Path"; Method = $Method; SkipHttpErrorCheck = $true; StatusCodeVariable = "code"; TimeoutSec = 300 }
    if ($Token) { $with.Headers = @{ Authorization = "Bearer $Token" } }
    if ($null -ne $Body) { $with.Body = ($Body | ConvertTo-Json -Depth 6); $with.ContentType = "application/json" }
    $answer = Invoke-RestMethod @with
    [pscustomobject]@{ Code = $code; Body = $answer }
}
function Wait-For([scriptblock]$Ready, [int]$Seconds) {
    $until = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $until) { try { if (& $Ready) { return $true } } catch { }; Start-Sleep 1 }
    return $false
}
# Waits for the program itself. "Start-Process -Wait" also waits for MedReach, which the installer opens and nobody closes.
function Run([string]$Program, [string]$With = "", [int]$Seconds = 600) {
    $start = @{ FilePath = $Program; PassThru = $true }
    if ($With) { $start.ArgumentList = $With }
    $p = Start-Process @start
    $null = $p.Handle
    if (-not $p.WaitForExit($Seconds * 1000)) { return "still busy after $Seconds s" }
    return $p.ExitCode
}
function Picture([string]$Name) {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $area = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = New-Object Drawing.Bitmap $area.Width, $area.Height
    [Drawing.Graphics]::FromImage($image).CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size)
    $image.Save((Join-Path $Pictures "$Name.png"))
}

$app = "$env:ProgramFiles\MedReach"
$laptop = "http://127.0.0.1:5280"
$online = "http://127.0.0.1:5290"
$home_ = "$env:LOCALAPPDATA\MedReach"
$tool = "$env:ProgramFiles\Microsoft SQL Server\160\Tools\Binn\SqlLocalDB.exe"

$code = Run $Setup "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=$Pictures\install.log"
Check "installed" ($code -eq 0) $code
Check "database installed" (Test-Path $tool)
Check "no private settings inside" (-not (Get-ChildItem $app -Recurse -Filter "*Local.json"))
$rules = @(Get-NetFirewallRule -DisplayName "MedReach Desktop" -ErrorAction SilentlyContinue)
Check "Wi-Fi may connect, the internet not" ($rules.Count -eq 2 -and @($rules | Get-NetFirewallAddressFilter | Where-Object RemoteAddress -ne "LocalSubnet").Count -eq 0) $rules.Count

"--- opened by the installer"
$clock = [Diagnostics.Stopwatch]::StartNew()
Check "starts by itself on a clean Windows" (Wait-For { (Invoke-WebRequest "http://127.0.0.1:5281/forgot-password" -TimeoutSec 5).StatusCode -eq 200 } 240)
"      took $([int]$clock.Elapsed.TotalSeconds) s"
if ($script:Failed) { Picture "0-not-started"; Get-Content "$home_\logs\desktop.log" -Tail 20; & $tool info MedReach; throw "MedReach did not start." }
Check "the records are in the user's own folder" (Test-Path "$home_\data\MedReach.mdf")
Check "says it is new" ((Call $laptop GET "api/cloud-connection/start").Body.new -eq $true)
Start-Sleep 15
Picture "1-new-computer"

$code = Run "$app\MedReach.exe" "" 30
Check "a second opening does not start a second copy" ($code -eq 0 -and @(Get-Process MedReach).Count -eq 1)
Stop-Process -Name MedReach -Force
Check "nothing stays behind when the window is ended" (Wait-For { -not (Get-Process Renaissance.Api, Renaissance.Web -ErrorAction SilentlyContinue) } 20)

"--- a pretend online server"
& $tool create Online 16.0 -s | Out-Null
# From a folder of its own: a program that is running cannot be replaced by the installer.
$far = "$env:RUNNER_TEMP\online"
New-Item -ItemType Directory -Force $far | Out-Null
Copy-Item "$app\api", "$app\runtime" $far -Recurse
$env:ASPNETCORE_ENVIRONMENT = "CloudTest"; $env:ASPNETCORE_URLS = $online
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\Online;Database=Online;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True"
$server = Start-Process "$far\api\Renaissance.Api.exe" -WorkingDirectory "$far\api" -PassThru -WindowStyle Hidden -RedirectStandardOutput "$Pictures\online.log"
$env:ASPNETCORE_ENVIRONMENT = $env:ASPNETCORE_URLS = $env:ConnectionStrings__DefaultConnection = $null
Check "online server runs" (Wait-For { (Call $online GET "api/settings/public").Code -eq 200 } 120)
$who = @{ organizationCode = "medreach"; userName = "admin"; password = "Admin@123" }
$o = (Call $online POST "api/auth/login" $who).Body.token
$made = Call $online POST "api/care-programs" @{ name = "Test trip"; programType = "Primary"; outreachCode = "HIM9"; startDate = (Get-Date).ToString("yyyy-MM-dd"); endDate = (Get-Date).AddDays(4).ToString("yyyy-MM-dd"); patientIdMode = "AutoSerial"; targetCommunity = "Uruk" } $o
$id = $made.Body.id
Check "outreach made" ($made.Code -lt 300 -and $id) ($made.Body | Out-String)
$null = Call $online POST "api/care-programs/$id/activate" $null $o
$stock = Call $online POST "api/stock/programs/$id" @{ name = "Paracetamol"; category = "Medicine"; quantity = 100; lowStockLevel = 2 } $o
Check "stock added" ($stock.Code -lt 300) ($stock.Body | Out-String)
$before = Call $online POST "api/care-programs/register-patient" @{ careProgramId = $id; fullName = "Online Before"; age = 30; ageUnit = "Years"; sex = "Female" } $o
Check "patient registered online before the trip" ($before.Code -lt 300) ($before.Body | Out-String)
Check "set to offline" ((Call $online PUT "api/care-programs/$id/setup/connection" @{ worksOffline = $true } $o).Code -eq 200)
# A real online server has real staff, not the example accounts.
$staff = Call $online POST "api/users" @{ userName = "amina"; fullName = "Amina"; password = "River-stone-88"; roleId = "a1000000-0000-0000-0000-000000000004"; isActive = $true; careProgramIds = @($id) } $o
Check "M&E officer added to the outreach" ($staff.Code -lt 300) ($staff.Body | Out-String)

# The same blood pressure rule in both programmes: high when either number is high.
foreach ($kind in @(@("Primary", "HIMB"), @("VisionFirstPlus", "VFPB"))) {
    $p = (Call $online POST "api/care-programs" @{ name = "Readings $($kind[1])"; programType = $kind[0]; outreachCode = $kind[1]; startDate = (Get-Date).ToString("yyyy-MM-dd"); endDate = (Get-Date).AddDays(4).ToString("yyyy-MM-dd"); patientIdMode = "AutoSerial"; targetCommunity = "Uruk" } $o).Body.id
    $null = Call $online POST "api/care-programs/$p/activate" $null $o
    foreach ($bp in @(@("Lower High", 107, 95), @("Both Normal", 107, 90), @("Upper High", 145, 85))) {
        $who2 = (Call $online POST "api/care-programs/register-patient" @{ careProgramId = $p; fullName = $bp[0]; age = 40; ageUnit = "Years"; sex = "Female" } $o).Body.id
        $null = Call $online POST "api/triage" @{ patientId = $who2; systolicBp = $bp[1]; diastolicBp = $bp[2] } $o
    }
    $rows = ((Call $online GET "api/stakeholders-dashboard/him-report?careProgramId=$p" $null $o).Body.indicators | Where-Object title -eq "Blood pressure").rows
    $high = ($rows | Where-Object label -eq "High").count; $normal = ($rows | Where-Object label -eq "Normal").count
    Check "$($kind[1]): 107/95 and 145/85 are high, 107/90 is normal" ($high -eq 2 -and $normal -eq 1) ($rows | Out-String)
}

"--- the outreach computer"
$env:Deployment__CloudApiBaseUrl = "$online/"
Start-Process "$app\MedReach.exe"
Check "opens again" (Wait-For { (Invoke-WebRequest "http://127.0.0.1:5281/forgot-password" -TimeoutSec 5).StatusCode -eq 200 } 120)
$got = Call $laptop POST "api/cloud-connection/start" ($who + @{ outreachCode = "HIM9" })
Check "connected, and got the outreach" ($got.Code -eq 200 -and $got.Body.outreaches[0] -eq "Test trip (HIM9)" -and $got.Body.patients -eq 1 -and $got.Body.stockItems -eq 1) ($got.Body | Out-String)
$l = (Call $laptop POST "api/auth/login" @{ organizationCode = "medreach"; userName = "amina"; password = "River-stone-88" }).Body.token
Check "staff sign in with their online password" ([bool]$l)
Check "example platform account is closed" ((Call $laptop POST "api/auth/login" @{ organizationCode = "platform"; userName = "platform"; password = "Platform@123" }).Code -eq 401)
$typed = Call $laptop POST "api/care-programs/register-patient" @{ careProgramId = $id; fullName = "Typed Offline"; age = 41; ageUnit = "Years"; sex = "Male" } $l
Check "patient registered on the computer" ($typed.Code -lt 300) ($typed.Body | Out-String)
$triage = Call $laptop POST "api/triage" @{ patientId = $typed.Body.id; weight = 61.5; height = 170; systolicBp = 120; diastolicBp = 80 } $l
Check "vitals saved on the computer" ($triage.Code -lt 300) ($triage.Body | Out-String)
$arrived = Wait-For { $s = (Call $laptop GET "api/cloud-connection/state").Body; $s.connected -and $s.waiting -eq 0 -and $s.problems -eq 0 -and $s.lastSentUtc } 150
Check "sent by itself" $arrived ((Call $laptop GET "api/field-forward/status" $null $l).Body | ConvertTo-Json -Depth 5)
$there = Call $online GET "api/patients" $null $o
Check "arrived online, once" (([regex]::Matches(($there.Body | ConvertTo-Json -Depth 8), "Typed Offline")).Count -eq 1) ($there.Body | ConvertTo-Json -Depth 4)
Check "got again without trouble" ((Call $laptop POST "api/cloud-connection/download" @{ outreachCode = "HIM9" } $l).Code -eq 200)

"--- the tablet app"
$page = Invoke-WebRequest "http://127.0.0.1:5121/some/page"
Check "tablet app opens on any of its pages" ($page.StatusCode -eq 200 -and $page.Content -match "<base href=`"/`"")
Check "tablet app is not tied to the online server" ($page.Content -notmatch "medreach.ecews.org" -and (Invoke-RestMethod "http://127.0.0.1:5121/appsettings.json").ApiBaseUrl -match "\{host\}")
$icons = (Invoke-RestMethod "http://127.0.0.1:5121/manifest.webmanifest").icons
Check "the tablet app has its icons" ($icons.Count -eq 3 -and -not ($icons | Where-Object { (Invoke-WebRequest "http://127.0.0.1:5121/$($_.src)").Headers["Content-Type"] -notmatch "image/png" }))
Check "missing files are missing" ((Invoke-WebRequest "http://127.0.0.1:5121/nothing.js" -SkipHttpErrorCheck).StatusCode -eq 404)
Check "tablets find the outreach" ((Call $laptop GET "api/lan/hello?code=him9").Body.hasOutreach -eq $true)

$browser = "$env:RUNNER_TEMP\browser"
New-Item -ItemType Directory -Force $browser | Out-Null
Copy-Item "$PSScriptRoot\test-tablet.js" $browser
Push-Location $browser
npm install --silent --no-audit --no-fund playwright-core@1 | Out-Null
node test-tablet.js "http://127.0.0.1:5121/login" "$Pictures\3-tablet.png"
Check "tablet login opens in a browser, with medreach filled in" ($LASTEXITCODE -eq 0)
Pop-Location
Start-Sleep 16
Picture "2-connected"

"--- closed and opened again"
Stop-Process -Name MedReach -Force
$null = Wait-For { -not (Get-Process Renaissance.Api, Renaissance.Web -ErrorAction SilentlyContinue | Where-Object Id -ne $server.Id) } 20
$clock.Restart()
Start-Process "$app\MedReach.exe"
Check "opens a third time" (Wait-For { (Invoke-WebRequest "http://127.0.0.1:5281/forgot-password" -TimeoutSec 5).StatusCode -eq 200 } 120)
"      took $([int]$clock.Elapsed.TotalSeconds) s"
Check "people stay signed in" ((Call $laptop GET "api/auth/me" $null $l).Code -eq 200)
Check "the records are still there" (([regex]::Matches(((Call $laptop GET "api/patients" $null $l).Body | ConvertTo-Json -Depth 8), "Typed Offline|Online Before")).Count -eq 2)
Check "the key still works" (Wait-For { (Call $laptop GET "api/cloud-connection/state").Body.online -and -not (Call $laptop GET "api/cloud-connection/state").Body.refused } 90)

"--- updated, then removed"
Stop-Process -Name MedReach -Force
Start-Sleep 2
$code = Run $Setup "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART"
Check "installed over itself" ($code -eq 0) $code
Check "opens after the update with its records" (Wait-For { (Call $laptop GET "api/cloud-connection/state").Body.connected } 120)
Stop-Process -Name MedReach -Force
Start-Sleep 2
$null = Run (Get-ChildItem "$app\unins*.exe").FullName "/VERYSILENT /SUPPRESSMSGBOXES" 120
Check "program removed" (Wait-For { -not (Test-Path "$app\MedReach.exe") } 60)
Start-Sleep 5
Check "records kept" (Test-Path "$home_\data\MedReach.mdf")
Check "Wi-Fi openings closed" (-not (Get-NetFirewallRule -DisplayName "MedReach Desktop" -ErrorAction SilentlyContinue))
Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
Copy-Item "$home_\logs" $Pictures -Recurse -Force

if ($script:Failed) { Get-Content "$home_\logs\desktop.log" -Tail 20 -ErrorAction SilentlyContinue; throw "$($script:Failed) check(s) failed." }
"All checks passed."
