<#
.SYNOPSIS
  The strict rules: build with every analyzer and style rule on, then count the findings and the
  suppressions against strict/baseline.json, which must equal them and can only shrink
  (strict/README.md).
.PARAMETER Prune
  Lower the baseline's counts to today's where they dropped. Never raises one. Without it, a
  count below the baseline fails.
#>
param([switch] $Prune)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$baselinePath = Join-Path $PSScriptRoot 'baseline.json'

# A `dotnet` with no SDKs can come first on PATH (C:\Program Files\dotnet on this PC); use
# Scoop's SDK then, as AGENTS.md describes.
$hasSdk = (Get-Command dotnet -ErrorAction SilentlyContinue) -and (dotnet --list-sdks 2>$null)
if (-not $hasSdk) {
    $scoopSdk = Join-Path $env:USERPROFILE 'scoop/apps/dotnet-sdk/current'
    if (-not (Test-Path (Join-Path $scoopSdk 'dotnet.exe'))) {
        Write-Host 'strict: no .NET SDK found on PATH or in Scoop (dotnet-sdk).' -ForegroundColor Red
        exit 1
    }
    $env:PATH = "$scoopSdk$([IO.Path]::PathSeparator)$env:PATH"
}

$projects = ([xml] (Get-Content (Join-Path $root 'GameBackdrop.slnx') -Raw)).SelectNodes('//Project') |
    ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_.Path) }
$findings = [System.Collections.Generic.List[object]]::new()

# Builds the solution in Release, then adds the analyzer and style warnings its compiles wrote
# to obj/<Folder>/.../strict.sarif to $findings, by project and rule. -Rules keeps only those
# rules; -Skip drops those.
function Add-BuildFindings([string] $Folder, [string[]] $BuildArgs, [string[]] $Rules, [string[]] $Skip) {
    $start = [DateTime]::UtcNow
    dotnet build (Join-Path $root 'GameBackdrop.slnx') -c Release --no-incremental -nologo -v q @BuildArgs
    if ($LASTEXITCODE -ne 0) {
        Write-Host "strict: the $Folder build failed (above)." -ForegroundColor Red
        exit 1
    }
    $sarifs = Get-ChildItem $root -Recurse -File -Filter strict.sarif |
        Where-Object { $_.FullName -match "[\\/]obj[\\/]$Folder[\\/]" -and $_.LastWriteTimeUtc -ge $start }
    $reported = @()
    foreach ($sarif in $sarifs) {
        $projectDir = $sarif.FullName -replace '[\\/]obj[\\/].*$', ''
        $project = (Get-ChildItem $projectDir -Filter *.csproj | Select-Object -First 1).BaseName
        $reported += $project
        $log = Get-Content $sarif.FullName -Raw | ConvertFrom-Json
        foreach ($result in $log.runs.results) {
            # Notes are info-level suggestions; a suppressed result is a tool's own documented
            # suppressor (xUnit's), since a source suppression is counted by the scan below.
            if ($result.level -notin 'warning', 'error') { continue }
            if ($result.PSObject.Properties['suppressions'] -and $result.suppressions) { continue }
            if ($Rules -and $result.ruleId -notin $Rules) { continue }
            if ($result.ruleId -in $Skip) { continue }
            $where = '(project)'
            $location = $result.locations | Select-Object -First 1
            if ($location) {
                $uri = [Uri] $location.physicalLocation.artifactLocation.uri
                $file = [IO.Path]::GetRelativePath($root, $uri.LocalPath) -replace '\\', '/'
                $where = "${file}:$($location.physicalLocation.region.startLine)"
            }
            $findings.Add([pscustomobject] @{ Project = $project; Rule = $result.ruleId; Where = $where })
        }
    }
    # Every project in the solution must have just written its SARIF, or its findings would go
    # uncounted.
    $silent = $projects | Where-Object { $_ -notin $reported }
    if ($silent) {
        Write-Host "strict: the $Folder build wrote no SARIF for $($silent -join ', ')." -ForegroundColor Red
        exit 1
    }
}

# 1. Build. Compiler warnings, a banned API in Core and a reference pointing the wrong way fail
#    here. Every analyzer and style rule but IDE0005 reports here: the compiler only runs IDE0005
#    with documentation comments on, and says so per project (EnableGenerateDocumentationFile),
#    so that rule comes from step 2 instead.
Add-BuildFindings Release -Skip EnableGenerateDocumentationFile

# 2. IDE0005, unnecessary usings, from a pass with documentation comments on, into bin/ and
#    obj/StrictDocs (Directory.Build.props). Its doc-comment warnings (CS1591...) aren't gated.
Add-BuildFindings StrictDocs -BuildArgs '-p:StrictDocs=true' -Rules IDE0005

# 3. Suppressions: pragmas, [SuppressMessage], NoWarn, lowered severities, null-forgiving `!`...
$scan = dotnet (Join-Path $root 'strict/Scan/bin/Release/net10.0/Scan.dll') $root
if ($LASTEXITCODE -ne 0) {
    Write-Host 'strict: the suppression scan failed (above).' -ForegroundColor Red
    exit 1
}
foreach ($hit in ($scan | ConvertFrom-Json)) {
    $findings.Add([pscustomobject] @{ Project = $hit.project; Rule = $hit.rule; Where = "$($hit.file):$($hit.line)" })
}

# 4. Compare with the baseline, keyed by project and rule, so moving or renaming a file never
#    fails it.
$current = @{}
foreach ($group in $findings | Group-Object Project, Rule) {
    $current[$group.Name] = $group.Group
}
$baseline = @{}
$baselineJson = Get-Content $baselinePath -Raw | ConvertFrom-Json
foreach ($projectEntry in $baselineJson.PSObject.Properties) {
    foreach ($ruleEntry in $projectEntry.Value.PSObject.Properties) {
        $baseline["$($projectEntry.Name), $($ruleEntry.Name)"] = [int] $ruleEntry.Value
    }
}

$failed = $false
foreach ($key in $current.Keys | Sort-Object) {
    $count = $current[$key].Count
    $allowed = if ($baseline.ContainsKey($key)) { $baseline[$key] } else { 0 }
    if ($count -le $allowed) { continue }
    $failed = $true
    $project, $rule = $key -split ', ', 2
    $what = if ($allowed -eq 0) { 'new' } else { "$count, baseline allows $allowed" }
    Write-Host "strict: $project $rule ($what):" -ForegroundColor Red
    foreach ($finding in $current[$key] | Sort-Object Where) {
        Write-Host "  $($finding.Where)"
    }
}

$dropped = @($baseline.Keys | Where-Object {
    $now = if ($current.ContainsKey($_)) { $current[$_].Count } else { 0 }
    $now -lt $baseline[$_]
} | Sort-Object)

if ($Prune -and $dropped) {
    $pruned = [ordered] @{}
    foreach ($key in $baseline.Keys | Sort-Object) {
        $now = if ($current.ContainsKey($key)) { $current[$key].Count } else { 0 }
        $keep = [Math]::Min($now, $baseline[$key])
        if ($keep -eq 0) { continue }
        $project, $rule = $key -split ', ', 2
        if (-not $pruned.Contains($project)) { $pruned[$project] = [ordered] @{} }
        $pruned[$project][$rule] = $keep
    }
    ($pruned | ConvertTo-Json -Depth 3) + "`n" | Set-Content $baselinePath -NoNewline -Encoding utf8NoBOM
    Write-Host "strict: pruned $($dropped.Count) count(s) in strict/baseline.json: $($dropped -join '; ')"
}
elseif ($dropped) {
    # Slack in the baseline would let a new finding of that rule in unseen, so a count below it
    # fails too, until the same change prunes it.
    $failed = $true
    foreach ($key in $dropped) {
        $now = if ($current.ContainsKey($key)) { $current[$key].Count } else { 0 }
        $project, $rule = $key -split ', ', 2
        Write-Host "strict: $project $rule is $now, below the baseline's $($baseline[$key]); run strict/check.ps1 -Prune in this change." -ForegroundColor Red
    }
}

if ($failed) {
    Write-Host 'strict: failed. Fix the findings above, or prune the counts that dropped; the baseline only shrinks (strict/README.md).' -ForegroundColor Red
    exit 1
}
Write-Host "strict: passed ($($findings.Count) findings and suppressions, matching strict/baseline.json)."
