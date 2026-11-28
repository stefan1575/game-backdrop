<#
.SYNOPSIS
Commit pictures into pr-<n>/ on the evidence branch, push it, and print Markdown for the PR.

.DESCRIPTION
  pwsh -NoProfile -File tools/proof.ps1 -Pr 47 shot-1.png shot-2.png

Works on git objects only (a temporary index, commit-tree, push), so the caller's checkout,
index and branch are never touched. Each file lands as pr-<n>/<its name>, replacing a file of
that name. The printed Markdown links each picture as
https://github.com/<repo>/blob/<commit>/pr-<n>/<name>?raw=true; other files get a plain link.

-Remote and -Branch are for a dry run: a local bare clone and a throwaway branch.
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)][ValidateRange(1, [int]::MaxValue)][int]$Pr,
    [Parameter(Mandatory, Position = 0, ValueFromRemainingArguments)][string[]]$Files,
    [string]$Remote = 'origin',
    [string]$Branch = 'evidence',
    [string]$Repo = 'stefan1575/game-backdrop'
)

$ErrorActionPreference = 'Stop'
$pictures = '.png', '.jpg', '.jpeg', '.gif', '.webp'

function Invoke-Git {
    $output = & git @args
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed (exit $LASTEXITCODE)." }
    $output
}

$paths = foreach ($file in $Files) {
    $full = (Resolve-Path -LiteralPath $file).Path
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { throw "Not a file: $file" }
    $full
}
$names = $paths | ForEach-Object { Split-Path -Leaf $_ }
if (($names | Sort-Object -Unique).Count -ne $names.Count) { throw 'Two files have the same name; they would land on one path.' }

$index = Join-Path ([IO.Path]::GetTempPath()) "proof-index-$([guid]::NewGuid().ToString('N'))"
try {
    # A push can lose a race with another one: start again from the branch's new tip.
    for ($attempt = 1; ; $attempt++) {
        # Exit 2: no such branch yet, so the first commit starts it as an orphan.
        & git ls-remote --exit-code --quiet $Remote "refs/heads/${Branch}" *> $null
        $parent = switch ($LASTEXITCODE) {
            0 { Invoke-Git fetch --quiet $Remote "refs/heads/${Branch}"; Invoke-Git rev-parse FETCH_HEAD }
            2 { $null }
            default { throw "Couldn't reach $Remote (git ls-remote exit $LASTEXITCODE)." }
        }

        $env:GIT_INDEX_FILE = $index
        if ($parent) { Invoke-Git read-tree $parent } else { Invoke-Git read-tree --empty }
        foreach ($path in $paths) {
            $blob = Invoke-Git hash-object -w --no-filters -- $path
            Invoke-Git update-index --add --cacheinfo "100644,$blob,pr-$Pr/$(Split-Path -Leaf $path)"
        }
        $tree = Invoke-Git write-tree
        Remove-Item Env:GIT_INDEX_FILE

        $message = "Evidence for PR #${Pr}: $($names -join ', ')"
        $commit = if ($parent) { Invoke-Git commit-tree $tree -p $parent -m $message } else { Invoke-Git commit-tree $tree -m $message }
        & git push --quiet $Remote "${commit}:refs/heads/${Branch}"
        if ($LASTEXITCODE -eq 0) { break }
        if ($attempt -ge 3) { throw "Couldn't push to $Remote $Branch." }
    }
}
finally {
    Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue
    Remove-Item $index -ErrorAction SilentlyContinue
}

Write-Host "proof: $Remote $Branch is at $commit" -ForegroundColor DarkGray
foreach ($name in $names) {
    $url = "https://github.com/$Repo/blob/$commit/pr-$Pr/$([uri]::EscapeDataString($name))?raw=true"
    if ($pictures -contains [IO.Path]::GetExtension($name).ToLowerInvariant()) { "![$name]($url)" } else { "[$name]($url)" }
}
