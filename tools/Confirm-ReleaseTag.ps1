# Verify the remote tag, including annotated tags, against the checkout being built.
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [switch]$AllowMissing,
    [switch]$CreateIfMissing
)
$ErrorActionPreference = 'Stop'
$ref = "refs/tags/$Tag"
git check-ref-format $ref
if ($LASTEXITCODE -ne 0) { throw "Invalid release tag: $Tag" }
$head = git rev-parse --verify 'HEAD^{commit}'
if ($LASTEXITCODE -ne 0) { throw 'Cannot identify the build commit' }

function Read-RemoteCommit {
    $lines = @(git ls-remote origin $ref "$ref^{}")
    if ($LASTEXITCODE -ne 0) { throw "Cannot verify $ref on origin" }
    $direct = $null
    foreach ($line in $lines) {
        $oid, $name = $line -split "\s+", 2
        if ($name -ceq "$ref^{}") { return $oid }
        if ($name -ceq $ref) { $direct = $oid }
    }
    return $direct
}

$remote = Read-RemoteCommit
if (-not $remote -and $CreateIfMissing) {
    # A non-forced explicit refspec cannot move an existing tag to another commit.
    git push origin "${head}:$ref"
    if ($LASTEXITCODE -ne 0) { throw "Cannot create $ref at $head" }
    $remote = Read-RemoteCommit
} elseif (-not $remote -and $AllowMissing) {
    return
}
if ($remote -cne $head) { throw "$ref points to '$remote'; the build is from '$head'. Not publishing." }
Write-Host "Verified $ref at $head"
