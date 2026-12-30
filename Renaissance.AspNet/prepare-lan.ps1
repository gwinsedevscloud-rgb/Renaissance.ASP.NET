# Copy an organization's setup from the cloud database to the laptop's LAN database, before an outreach trip.
# Run it while the laptop has internet. It only reads from the cloud; it writes to the local MedReachLan database.
#
# Copies, keeping the cloud IDs: the organization, roles and their module access, the organization's users
# (with their real passwords) and their module access, facility settings, clinic module configuration,
# care programs with their medicines, stock and lab tests, printed card codes, existing patients, program staff and
# approved tablets.
#
# Usage:
#   .\prepare-lan.ps1                              # copy ECEWS
#   .\prepare-lan.ps1 -OrganizationCode demo-org   # copy another organization
#
# The cloud connection string is read from backend\Renaissance.Api\appsettings.Development.Local.json,
# or from -SourceConnectionString, or from the MEDREACH_CLOUD_CONNECTION environment variable.

param(
    [string]$OrganizationCode = "ecews",
    [string]$SourceConnectionString
)

$ErrorActionPreference = "Stop"

$Root = $PSScriptRoot
$ApiDir = Join-Path $Root "backend\Renaissance.Api"

function Get-ConnectionStringFromFile {
    param([string]$Path)

    if (-not (Test-Path $Path)) {
        return $null
    }

    $json = Get-Content $Path -Raw | ConvertFrom-Json
    if ($json.ConnectionStrings -and $json.ConnectionStrings.DefaultConnection) {
        return $json.ConnectionStrings.DefaultConnection
    }

    return $null
}

function Resolve-SourceConnectionString {
    if ($SourceConnectionString) {
        return $SourceConnectionString
    }

    $fromFile = Get-ConnectionStringFromFile (Join-Path $ApiDir "appsettings.Development.Local.json")
    if ($fromFile) {
        return $fromFile
    }

    if ($env:MEDREACH_CLOUD_CONNECTION) {
        return $env:MEDREACH_CLOUD_CONNECTION
    }

    throw "Cloud connection string not found. Put it in backend\Renaissance.Api\appsettings.Development.Local.json, or pass -SourceConnectionString."
}

function Resolve-TargetConnectionString {
    $local = Get-ConnectionStringFromFile (Join-Path $ApiDir "appsettings.Lan.Local.json")
    if ($local) {
        return $local
    }

    return Get-ConnectionStringFromFile (Join-Path $ApiDir "appsettings.Lan.json")
}

function Open-Connection {
    param([string]$ConnectionString, [string]$Label)

    $connection = New-Object System.Data.SqlClient.SqlConnection $ConnectionString
    try {
        $connection.Open()
    }
    catch {
        throw "Could not connect to the $Label database: $($_.Exception.Message)"
    }

    return $connection
}

function Invoke-Scalar {
    param($Connection, [string]$Sql, $Transaction = $null, [hashtable]$Parameters = @{})

    $command = $Connection.CreateCommand()
    $command.CommandText = $Sql
    $command.CommandTimeout = 120
    if ($Transaction) { $command.Transaction = $Transaction }
    foreach ($name in $Parameters.Keys) { [void]$command.Parameters.AddWithValue($name, $Parameters[$name]) }
    return $command.ExecuteScalar()
}

function Invoke-NonQuery {
    param($Connection, [string]$Sql, $Transaction, [hashtable]$Parameters = @{})

    $command = $Connection.CreateCommand()
    $command.CommandText = $Sql
    $command.CommandTimeout = 120
    $command.Transaction = $Transaction
    foreach ($name in $Parameters.Keys) { [void]$command.Parameters.AddWithValue($name, $Parameters[$name]) }
    return $command.ExecuteNonQuery()
}

function Read-SourceRows {
    param([string]$Table, [string]$Where)

    $command = $script:Source.CreateCommand()
    $command.CommandText = "SELECT * FROM [$Table] WHERE $Where"
    $command.CommandTimeout = 120
    [void]$command.Parameters.AddWithValue("@TenantId", $script:TenantId)

    $rows = New-Object System.Data.DataTable
    $adapter = New-Object System.Data.SqlClient.SqlDataAdapter $command
    [void]$adapter.Fill($rows)
    return ,$rows
}

# Copies rows from the cloud into the LAN database.
#   Key        columns that identify a row; matching rows are updated, new ones inserted.
#   Keep       column -> SQL expression (t = LAN row, s = cloud row) for values the laptop must not lose.
#   Replace    link tables: delete the LAN rows in ReplaceScope, then insert the cloud rows.
function Sync-Table {
    param(
        [string]$Table,
        [string]$Where,
        [string[]]$Key = @("Id"),
        [hashtable]$Keep = @{},
        [switch]$Replace,
        [string]$ReplaceScope
    )

    $rows = Read-SourceRows $Table $Where
    $tx = $script:Transaction

    if ($Replace) {
        [void](Invoke-NonQuery $script:Target "DELETE FROM [$Table] WHERE $ReplaceScope" $tx @{ "@TenantId" = $script:TenantId })
    }

    if ($rows.Rows.Count -eq 0) {
        Write-Host ("  {0,-24} 0" -f $Table)
        return
    }

    $identity = @()
    $identityCommand = $script:Target.CreateCommand()
    $identityCommand.Transaction = $tx
    $identityCommand.CommandText = "SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(@t) AND is_identity = 1"
    [void]$identityCommand.Parameters.AddWithValue("@t", $Table)
    $reader = $identityCommand.ExecuteReader()
    while ($reader.Read()) { $identity += $reader.GetString(0) }
    $reader.Close()

    [void](Invoke-NonQuery $script:Target "IF OBJECT_ID('tempdb..#stage') IS NOT NULL DROP TABLE #stage; SELECT TOP 0 * INTO #stage FROM [$Table];" $tx)

    $bulk = New-Object System.Data.SqlClient.SqlBulkCopy($script:Target, [System.Data.SqlClient.SqlBulkCopyOptions]::KeepIdentity, $tx)
    $bulk.DestinationTableName = "#stage"
    foreach ($column in $rows.Columns) { [void]$bulk.ColumnMappings.Add($column.ColumnName, $column.ColumnName) }
    $bulk.WriteToServer($rows)
    $bulk.Close()

    $columns = @($rows.Columns | ForEach-Object { $_.ColumnName } | Where-Object { $identity -notcontains $_ })
    $insertList = ($columns | ForEach-Object { "[$_]" }) -join ", "
    $valueList = ($columns | ForEach-Object { "s.[$_]" }) -join ", "

    if ($Replace) {
        $sql = "INSERT INTO [$Table] ($insertList) SELECT $valueList FROM #stage s;"
    }
    else {
        $on = ($Key | ForEach-Object { "t.[$_] = s.[$_]" }) -join " AND "
        $updates = @($columns | Where-Object { $Key -notcontains $_ } | ForEach-Object {
            if ($Keep.ContainsKey($_)) { "t.[$_] = $($Keep[$_])" } else { "t.[$_] = s.[$_]" }
        })
        $matched = if ($updates.Count -gt 0) { "WHEN MATCHED THEN UPDATE SET $($updates -join ', ')" } else { "" }
        $sql = "MERGE [$Table] AS t USING #stage AS s ON $on $matched WHEN NOT MATCHED THEN INSERT ($insertList) VALUES ($valueList);"
    }

    [void](Invoke-NonQuery $script:Target $sql $tx)
    Write-Host ("  {0,-24} {1}" -f $Table, $rows.Rows.Count)
}

$sourceConnection = Resolve-SourceConnectionString
$targetConnection = Resolve-TargetConnectionString
if (-not $targetConnection) {
    throw "LAN connection string not found in backend\Renaissance.Api\appsettings.Lan.json."
}

Write-Host "Connecting to the cloud database..." -ForegroundColor Cyan
$script:Source = Open-Connection $sourceConnection "cloud"
Write-Host "Connecting to the LAN database..." -ForegroundColor Cyan
$script:Target = Open-Connection $targetConnection "LAN"

try {
    $migrationSql = "SELECT TOP 1 MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId DESC"
    $sourceVersion = Invoke-Scalar $script:Source $migrationSql
    $targetVersion = $null
    try { $targetVersion = Invoke-Scalar $script:Target $migrationSql } catch { }
    if (-not $targetVersion) {
        throw "The LAN database is not set up yet. Run .\start-lan.ps1 once, wait for it to start, then rerun this script."
    }
    if ($sourceVersion -ne $targetVersion) {
        throw "Database versions differ (cloud: $sourceVersion, LAN: $targetVersion). Update this laptop to the same MedReach version as the cloud, run .\start-lan.ps1 once, then rerun."
    }

    $tenant = Invoke-Scalar $script:Source "SELECT Id FROM tenant WHERE Code = @code" -Parameters @{ "@code" = $OrganizationCode }
    if (-not $tenant) {
        throw "Organization '$OrganizationCode' was not found in the cloud database."
    }
    $script:TenantId = [guid]$tenant

    Write-Host "Copying organization '$OrganizationCode' to the laptop (rows copied):" -ForegroundColor Cyan
    $script:Transaction = $script:Target.BeginTransaction()

    $tenantUsers = "UserId IN (SELECT Id FROM app_user WHERE TenantId = @TenantId)"
    $tenantPrograms = "CareProgramId IN (SELECT Id FROM care_program WHERE TenantId = @TenantId)"

    Sync-Table "tenant" "Id = @TenantId"
    Sync-Table "app_role" "1 = 1"
    Sync-Table "role_module_access" "1 = 1" -Replace -ReplaceScope "1 = 1"
    Sync-Table "app_user" "TenantId = @TenantId"
    Sync-Table "user_module_access" $tenantUsers -Replace -ReplaceScope $tenantUsers
    Sync-Table "hospital_settings" "TenantId = @TenantId" -Key @("TenantId")
    Sync-Table "hospital_module_config" "1 = 1" -Replace -ReplaceScope "1 = 1"
    Sync-Table "module_referral_link" "1 = 1" -Replace -ReplaceScope "1 = 1"
    # A rerun must never move the laptop's serial counter backwards, or it would hand out numbers it already used.
    Sync-Table "care_program" "TenantId = @TenantId" -Keep @{
        "NextSerialNumber" = "CASE WHEN t.NextSerialNumber > s.NextSerialNumber THEN t.NextSerialNumber ELSE s.NextSerialNumber END"
    }
    Sync-Table "patient" "TenantId = @TenantId"
    # Cards already used on the laptop stay used.
    Sync-Table "program_patient_id" $tenantPrograms -Keep @{
        "Status" = "CASE WHEN t.PatientId IS NOT NULL THEN t.Status ELSE s.Status END"
        "PatientId" = "CASE WHEN t.PatientId IS NOT NULL THEN t.PatientId ELSE s.PatientId END"
        "RegisteredAtUtc" = "CASE WHEN t.PatientId IS NOT NULL THEN t.RegisteredAtUtc ELSE s.RegisteredAtUtc END"
    }
    Sync-Table "care_program_staff" $tenantPrograms -Replace -ReplaceScope $tenantPrograms
    Sync-Table "program_drug" $tenantPrograms
    # Once items were given out from the laptop, its own count is the right one.
    Sync-Table "outreach_stock_item" $tenantPrograms -Keep @{
        "QuantityOnHand" = "CASE WHEN EXISTS (SELECT 1 FROM outreach_stock_movement m WHERE m.StockItemId = t.Id AND m.SourceRecordId IS NOT NULL) THEN t.QuantityOnHand ELSE s.QuantityOnHand END"
    }
    $tenantStock = "StockItemId IN (SELECT i.Id FROM outreach_stock_item i JOIN care_program p ON p.Id = i.CareProgramId WHERE p.TenantId = @TenantId)"
    Sync-Table "outreach_stock_day" $tenantStock -Replace -ReplaceScope $tenantStock
    # Tablets approved online need no second approval on the laptop.
    Sync-Table "field_device" "TenantId = @TenantId" -Key @("TenantId", "DeviceId")

    $script:Transaction.Commit()
    Write-Host ""
    Write-Host "Done. On the laptop, sign in with organization code '$OrganizationCode' and the same users and passwords as online." -ForegroundColor Green

    $offline = $script:Target.CreateCommand()
    $offline.CommandText = "SELECT OutreachCode, Name FROM care_program WHERE TenantId = @TenantId AND Status = 'Active' AND Archived = 0 AND WorksOffline = 1 ORDER BY OutreachCode"
    [void]$offline.Parameters.AddWithValue("@TenantId", $script:TenantId)
    $reader = $offline.ExecuteReader()
    while ($reader.Read()) {
        Write-Host ("Offline outreach {0}: {1}. Its tablets look for medreach-{2}.local" -f $reader.GetString(0), $reader.GetString(1), $reader.GetString(0).ToLowerInvariant()) -ForegroundColor Green
    }
    $reader.Close()

    Write-Host "Do not register patients for this organization's programs in the cloud while the laptop is out, or their numbers can clash." -ForegroundColor Yellow
}
catch {
    if ($script:Transaction -and $script:Transaction.Connection) {
        $script:Transaction.Rollback()
        Write-Host "Nothing was changed on the laptop." -ForegroundColor Yellow
    }
    throw
}
finally {
    $script:Source.Close()
    $script:Target.Close()
}
