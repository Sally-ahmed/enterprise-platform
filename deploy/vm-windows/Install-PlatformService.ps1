<#
Installs or upgrades one service on a Windows VM as a Windows Service. Run as administrator.
  .\Install-PlatformService.ps1 -Name audit -Source .\win-x64\audit -Version 0.1.0
  .\Install-PlatformService.ps1 -Name audit -Version 0.1.0 -Rollback
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9-]+$')][string]$Name,
    [string]$Source,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9._-]+$')][string]$Version,
    [string]$Root = 'C:\Platform',
    [switch]$Rollback
)
$ErrorActionPreference = 'Stop'
$service = "Platform-$Name"
$target = Join-Path $Root "$Name\$Version"
$settings = Join-Path $Root "settings\$Name.json"
$data = Join-Path $Root "data\$Name"

if (-not $Rollback) {
    if (Test-Path $target) { throw "$target already exists; use a new version number." }
    Copy-Item $Source $target -Recurse
}
$config = Get-ChildItem $target -Filter '*.runtimeconfig.json' | Select-Object -First 1
if (-not $config) { throw "No program found in $target" }
$exe = Join-Path $target ($config.Name -replace '\.runtimeconfig\.json$', '.exe')

$existing = Get-Service $service -ErrorAction SilentlyContinue
if ($existing -and $existing.Status -ne 'Stopped') { Stop-Service $service; $existing.WaitForStatus('Stopped', '00:01:00') }

$command = "`"$exe`" --contentRoot `"$target`""
if ($existing) {
    Set-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$service" -Name ImagePath -Value $command
} else {
    New-Service -Name $service -BinaryPathName $command -StartupType Automatic -DisplayName "Platform $Name" | Out-Null
    & sc.exe config $service obj= "NT SERVICE\$service" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not set the service account.' }
    & sc.exe failure $service reset= 86400 actions= restart/5000/restart/5000/restart/60000 | Out-Null
}
New-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$service" -Name Environment -PropertyType MultiString `
    -Value @("PLATFORM_CONFIG=$settings") -Force | Out-Null

# The service runs under its own low-privilege account: it can read its settings and write only to its data folder.
New-Item $data, (Split-Path $settings) -ItemType Directory -Force | Out-Null
& icacls $data /grant "NT SERVICE\${service}:(OI)(CI)M" | Out-Null
& icacls $target /grant "NT SERVICE\${service}:(OI)(CI)RX" | Out-Null

if (Test-Path $settings) {
    & icacls $settings /inheritance:r /grant 'BUILTIN\Administrators:F' 'NT AUTHORITY\SYSTEM:F' "NT SERVICE\${service}:R" | Out-Null
    Start-Service $service
    Get-Service $service
} else {
    Write-Warning "Create $settings (see deploy/settings), then run this again with -Rollback to apply permissions and start."
}
