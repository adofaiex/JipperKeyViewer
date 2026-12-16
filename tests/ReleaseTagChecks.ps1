# Runs against a temporary local bare repository. Never contacts the project's remote.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$confirm = Join-Path $repo 'tools/Confirm-ReleaseTag.ps1'
$work = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ("jkv-release-check-" + [guid]::NewGuid())))
function CheckedGit {
    & git @args
    if ($LASTEXITCODE -ne 0) { throw "git $args failed" }
}
Push-Location $work.FullName
try {
    CheckedGit init --quiet --bare remote.git
    CheckedGit init --quiet checkout
    Push-Location checkout
    try {
        CheckedGit config user.name Fixture
        CheckedGit config user.email fixture@localhost
        CheckedGit config commit.gpgSign false
        CheckedGit config tag.gpgSign false
        CheckedGit config core.hooksPath no-hooks
        CheckedGit remote add origin (Join-Path $work.FullName 'remote.git')
        CheckedGit commit --quiet --allow-empty -m base
        CheckedGit tag -a v1.2.3 -m annotated
        CheckedGit push --quiet origin refs/tags/v1.2.3
        & $confirm -Tag 'v1.2.3'
        & $confirm -Tag '1.2.4' -AllowMissing
        if (CheckedGit ls-remote origin refs/tags/1.2.4) { throw 'Preflight must not publish a tag' }
        & $confirm -Tag '1.2.4' -CreateIfMissing
        & $confirm -Tag '1.2.4'
        CheckedGit commit --quiet --allow-empty -m different
        foreach ($tag in 'v1.2.3','1.2.4') {
            $refused = $false
            try { & $confirm -Tag $tag -CreateIfMissing }
            catch { $refused = $_.Exception.Message.Contains('Not publishing') }
            if (-not $refused) { throw "Wrong source was accepted for $tag" }
        }

        foreach ($rel in @('tools/SetVersion.ps1','JipperKeyViewer/Info.json','Repository.json',
                'JipperKeyViewer.Loader.Melon/MelonEntry.cs','JipperKeyViewer/Properties/AssemblyInfo.cs',
                'JipperKeyViewer.Loader.UMM/Properties/AssemblyInfo.cs','JipperKeyViewer.Loader.Melon/Properties/AssemblyInfo.cs')) {
            $dest = Join-Path (Get-Location) $rel
            [IO.Directory]::CreateDirectory((Split-Path -Parent $dest)) | Out-Null
            Copy-Item -LiteralPath (Join-Path $repo $rel) -Destination $dest
        }
        foreach ($tag in 'v1.7.4','V1.7.4','v1.7.4-rc.1','v1.7.4-RC.1') {
            & ./tools/SetVersion.ps1 -Version $tag
            $info = Get-Content -Raw -LiteralPath JipperKeyViewer/Info.json | ConvertFrom-Json
            $updater = Get-Content -Raw -LiteralPath Repository.json | ConvertFrom-Json
            if ($info.Version -cne $tag.Substring(1)) { throw "Changed version spelling: $tag" }
            $expected = if ($tag.Contains('-')) { 'V1.7.4' } else { $tag }
            if ($updater.Releases[0].DownloadUrl -cnotlike "*/$expected/*") { throw "Incorrect stable download tag after $tag" }
        }
        Write-Output 'PASS: release source pinning and exact version spelling'
    } finally { Pop-Location }
} finally {
    Pop-Location
    # Git marks loose objects read-only on Windows, even in this disposable repository.
    Get-ChildItem -LiteralPath $work.FullName -Recurse -Force -File |
        Where-Object IsReadOnly | ForEach-Object { $_.IsReadOnly = $false }
    [IO.Directory]::Delete($work.FullName, $true)
}
