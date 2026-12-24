# Windows build agents: same result as publish.sh. Example: scripts/publish.ps1 win-x64
param([Parameter(ValueFromRemainingArguments)][string[]]$Rids = @('win-x64'))
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
function Run([scriptblock]$Command) { & $Command; if ($LASTEXITCODE -ne 0) { throw "Failed ($LASTEXITCODE): $Command" } }

Push-Location angular; Run { npm ci }; Run { npm run build }; Pop-Location
Push-Location templates/portal/web; Run { npm install --no-audit --no-fund }; Run { npm run build }; Pop-Location

$projects = [ordered]@{ 'sample-portal' = 'templates/portal/api' }
foreach ($dir in Get-ChildItem dotnet/services -Directory) { $projects[($dir.Name -replace 'Service$', '').ToLower()] = $dir.FullName }
foreach ($rid in $Rids) {
    foreach ($name in $projects.Keys) {
        $out = "artifacts/$rid/$name"
        if (Test-Path $out) { Remove-Item $out -Recurse -Force }
        Run { dotnet publish $projects[$name] -c Release -r $rid --self-contained -o $out -v quiet --nologo }
        Remove-Item "$out/appsettings.Development.json" -ErrorAction SilentlyContinue
        if ($name -eq 'sample-portal') {
            New-Item "$out/wwwroot" -ItemType Directory -Force | Out-Null
            Copy-Item templates/portal/web/dist/* "$out/wwwroot" -Recurse -Force
        }
        Write-Output $out
    }
}
