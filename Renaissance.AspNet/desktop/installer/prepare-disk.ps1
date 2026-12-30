# SQL Server cannot use some newer disks on Windows 11 until Windows is told to present them with 4 KB sectors.
# Microsoft's own fix: https://learn.microsoft.com/troubleshoot/sql/database-engine/database-file-operations/troubleshoot-os-4kb-disk-sector-size
# Exit code 10: the setting was made, and Windows has to restart once.
$ErrorActionPreference = "Stop"
try {
    $drive = $env:SystemDrive
    $line = & "$env:SystemRoot\System32\fsutil.exe" fsinfo sectorinfo $drive | Where-Object { $_ -match 'PhysicalBytesPerSectorForAtomicity' }
    if ($line -match ':\s*(\d+)' -and [int]$Matches[1] -gt 4096) {
        $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\stornvme\Parameters\Device'
        $current = (Get-ItemProperty -Path $key -Name ForcedPhysicalSectorSizeInBytes -ErrorAction SilentlyContinue).ForcedPhysicalSectorSizeInBytes
        if (-not $current) {
            if (-not (Test-Path $key)) { New-Item -Path $key -Force | Out-Null }
            New-ItemProperty -Path $key -Name ForcedPhysicalSectorSizeInBytes -PropertyType MultiString -Value '* 4095' -Force | Out-Null
            exit 10
        }
    }
}
catch { }
exit 0
