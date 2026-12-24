<#
Gives or removes one person's access to one Azure Repos repository. Started by azure-pipelines.yml after approval.

Each repository gets two groups, made on first use: "Repo <name> - Read" and "Repo <name> - Contribute".
People are added to a group, never given permissions one by one, so Project settings > Permissions always shows who has what.
Safe to run again: it sets the wanted state and does not mind if it is already there.
#>
param(
    [string] $Action = $env:ACCESS_ACTION,
    [string] $Repository = $env:ACCESS_REPOSITORY,
    [string] $User = $env:ACCESS_USER,
    [string] $Access = $env:ACCESS_LEVEL,
    [string] $OrganizationUrl = $env:SYSTEM_COLLECTIONURI,
    [string] $GraphUrl
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$Permissions = @{
    Read       = @('GenericRead')
    Contribute = @('GenericRead', 'GenericContribute', 'CreateBranch', 'CreateTag', 'PullRequestContribute')
}

if ($Action -cnotin 'Grant', 'Revoke') { throw "Action must be Grant or Revoke." }
if ($Action -ceq 'Grant' -and $Access -cnotin 'Read', 'Contribute') { throw "Access must be Read or Contribute." }
if ($User -notmatch '^[^@\s]+@[^@\s]+\.[^@\s]+$') { throw "User must be an e-mail address." }
if ($Repository -notmatch '^([^/]+)/([^/]+)$') { throw "Repository must be written as Project/Repository." }
$projectName, $repoName = $Matches[1], $Matches[2]

$OrganizationUrl = "$OrganizationUrl".TrimEnd('/')
if (-not $GraphUrl) {
    # Both address styles are in use: https://dev.azure.com/org and https://org.visualstudio.com
    if ($OrganizationUrl -match '^https://dev\.azure\.com/([^/]+)$' -or $OrganizationUrl -match '^https://([^./]+)\.visualstudio\.com$') {
        $GraphUrl = "https://vssps.dev.azure.com/$($Matches[1])"
    }
    else { throw "This works with Azure DevOps Services only, not with '$OrganizationUrl'." }
}

# 499b84ac-... is Azure DevOps itself. The token belongs to the service connection's identity and lasts about an hour.
$token = az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken --output tsv
if ($LASTEXITCODE -ne 0 -or -not $token) { throw "Could not sign in to Azure DevOps with the service connection." }

function Invoke-Ado([string] $Method, [string] $Url, $Body, [switch] $MissingIsNull) {
    $request = @{
        Method = $Method; Uri = $Url; Headers = @{ Authorization = "Bearer $token" }; ContentType = 'application/json; charset=utf-8'
        SkipHttpErrorCheck = $true; StatusCodeVariable = 'status'; ResponseHeadersVariable = 'headers'
    }
    if ($null -ne $Body) { $request.Body = ConvertTo-Json $Body -Depth 6 -Compress }
    $result = Invoke-RestMethod @request
    if ($status -eq 404 -and $MissingIsNull) { return $null }
    # 203 is the sign-in page, which Azure DevOps sends in place of a 401.
    if ($status -ge 400 -or $status -eq 203) {
        $detail = if ($result -is [psobject] -and $result.PSObject.Properties['message']) { $result.message } else { 'no details' }
        throw "Azure DevOps refused $Method $(([uri] $Url).AbsolutePath) ($status): $detail"
    }
    $script:nextPage = if ($headers -and $headers['X-MS-ContinuationToken']) { $headers['X-MS-ContinuationToken'] | Select-Object -First 1 } else { $null }
    return $result
}
function Esc([string] $s) { [uri]::EscapeDataString($s) }

# ---- Find the repository and the person ----
$repo = Invoke-Ado GET "$OrganizationUrl/$(Esc $projectName)/_apis/git/repositories/$(Esc $repoName)?api-version=7.1" -MissingIsNull
if (-not $repo) { throw "No repository '$Repository', or the service connection's identity cannot see it." }

$found = Invoke-Ado POST "$GraphUrl/_apis/graph/subjectquery?api-version=7.1-preview.1" @{ query = $User; subjectKind = @('User') }
# The search also returns near matches, so accept only the exact address.
$people = @($found.value | Where-Object { $_.principalName -eq $User -or $_.mailAddress -eq $User })
if ($people.Count -eq 0) { throw "'$User' is not in this Azure DevOps organization. Add them under Organization settings > Users first." }
if ($people.Count -gt 1) { throw "More than one person matches '$User'. Remove the duplicate under Organization settings > Users." }
$person = $people[0]

# ---- Groups of this project ----
$scope = (Invoke-Ado GET "$GraphUrl/_apis/graph/descriptors/$($repo.project.id)?api-version=7.1-preview.1").value
$groups = @()
$page = $null
do {
    $more = if ($page) { "&continuationToken=$(Esc $page)" } else { '' }
    $groups += @((Invoke-Ado GET "$GraphUrl/_apis/graph/groups?scopeDescriptor=$(Esc $scope)$more&api-version=7.1-preview.1").value)
    $page = $script:nextPage
} while ($page)

# Found by this mark, not by name, so a group someone else made is never used by mistake.
function Get-Mark([string] $level) { "[repo-access:$($repo.id):$level]" }
function Find-Group([string] $level) {
    $mark = Get-Mark $level
    $groups | Where-Object { "$($_.description)".Contains($mark) } | Select-Object -First 1
}

function New-RepoGroup([string] $level) {
    Write-Host "Creating group 'Repo $($repo.name) - $level'."
    Invoke-Ado POST "$GraphUrl/_apis/graph/groups?scopeDescriptor=$(Esc $scope)&api-version=7.1-preview.1" @{
        displayName = "Repo $($repo.name) - $level"
        description = "Managed by the repo-access pipeline. Do not edit. $(Get-Mark $level)"
    }
}

function Set-GroupPermission($group, [string] $level) {
    # Ids and permission bits are looked up by name, so nothing here depends on remembered numbers.
    $namespace = @((Invoke-Ado GET "$OrganizationUrl/_apis/securitynamespaces?api-version=7.1").value | Where-Object { $_.name -ceq 'Git Repositories' })
    if ($namespace.Count -ne 1) { throw "Could not find the 'Git Repositories' permission set." }
    $allow = 0
    foreach ($name in $Permissions[$level]) {
        $bit = @($namespace[0].actions | Where-Object { $_.name -ceq $name })
        if ($bit.Count -ne 1) { throw "Azure DevOps has no permission called '$name'." }
        $allow = $allow -bor $bit[0].bit
    }

    # A new group can take a moment to appear here.
    $identity = $null
    for ($try = 1; $try -le 6 -and -not $identity; $try++) {
        if ($try -gt 1) { Start-Sleep -Seconds 3 }
        $identity = (Invoke-Ado GET "$GraphUrl/_apis/identities?subjectDescriptors=$(Esc $group.descriptor)&api-version=7.1").value | Where-Object { $_ } | Select-Object -First 1
    }
    if (-not $identity) { throw "Azure DevOps has not finished creating the group. Run the pipeline again in a minute." }

    $null = Invoke-Ado POST "$OrganizationUrl/_apis/accesscontrolentries/$($namespace[0].namespaceId)?api-version=7.1" @{
        token = "repoV2/$($repo.project.id)/$($repo.id)"
        merge = $false
        accessControlEntries = @(@{ descriptor = $identity.descriptor; allow = $allow; deny = 0 })
    }
}

function Get-MembershipUrl($group) { "$GraphUrl/_apis/graph/memberships/$(Esc $person.descriptor)/$(Esc $group.descriptor)?api-version=7.1-preview.1" }
function Test-Member($group) { $null -ne (Invoke-Ado GET (Get-MembershipUrl $group) -MissingIsNull) }

# ---- Make the change ----
$wanted = if ($Action -ceq 'Grant') { $Access } else { $null }
if ($wanted) {
    $group = Find-Group $wanted
    if (-not $group) { $group = New-RepoGroup $wanted }
    Set-GroupPermission $group $wanted
    $null = Invoke-Ado PUT (Get-MembershipUrl $group)
    if (-not (Test-Member $group)) { throw "The person was not added to the group." }
}
foreach ($level in $Permissions.Keys | Where-Object { $_ -ne $wanted }) {
    $other = Find-Group $level
    if ($other -and (Test-Member $other)) {
        $null = Invoke-Ado DELETE (Get-MembershipUrl $other)
        if (Test-Member $other) { throw "The person was not removed from '$($other.displayName)'." }
        Write-Host "Removed from '$($other.displayName)'."
    }
}
if ($wanted) { Write-Host "Done: $($person.displayName) has $wanted on $Repository." }
else { Write-Host "Done: $($person.displayName) no longer has access to $Repository through this pipeline." }

# ---- Say so if other groups may give more than was approved ----
$ups = @((Invoke-Ado GET "$GraphUrl/_apis/graph/Memberships/$(Esc $person.descriptor)?direction=Up&api-version=7.1-preview.1").value | Where-Object { $_ } | ForEach-Object { $_.containerDescriptor })
$others = @($groups | Where-Object { $_.descriptor -in $ups -and "$($_.description)" -notmatch '\[repo-access:' } | ForEach-Object { $_.displayName })
if ($others.Count) {
    Write-Host "##vso[task.logissue type=warning]$($person.displayName) is also in: $($others -join ', '). Those groups may give access to this and other repositories."
}
