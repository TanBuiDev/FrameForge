[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Import','Update','Verify')][string]$Mode,
    [switch]$Push
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Invoke-Git {
    param([Parameter(Mandatory)][string[]]$Arguments)
    & git @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Git failed ($LASTEXITCODE): git $($Arguments -join ' ')"
    }
}

$root = (Invoke-Git -Arguments @('-C', $PSScriptRoot, 'rev-parse', '--show-toplevel') | Select-Object -Last 1).Trim()
Push-Location $root
try {
    $lock = Get-Content -Raw -LiteralPath 'third_party/upstream-lock.json' | ConvertFrom-Json
    if ($lock.schemaVersion -ne 1 -or $lock.upstreams.Count -ne 6) { throw 'Invalid upstream lock manifest.' }
    if ($Mode -ne 'Verify') {
        if ((Invoke-Git -Arguments @('branch','--show-current')) -ne 'main') { throw 'Run from main.' }
        if (Invoke-Git -Arguments @('status','--porcelain')) { throw 'Working tree must be clean.' }
        Invoke-Git -Arguments @('fetch','--no-tags','--no-recurse-submodules','origin','main')
        $remoteHead = (Invoke-Git -Arguments @('rev-parse','FETCH_HEAD')).Trim()
        Invoke-Git -Arguments @('merge-base','--is-ancestor',$remoteHead,'HEAD')
    }

    foreach ($u in $lock.upstreams) {
        if ($u.prefix -notmatch '^third_party/[a-z0-9.-]+$' -or
            $u.url -notmatch '^https://github\.com/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\.git$' -or
            $u.commit -notmatch '^[0-9a-f]{40}$' -or $u.tree -notmatch '^[0-9a-f]{40}$') {
            throw "Invalid lock entry: $($u.name)"
        }
        $prefix = [string]$u.prefix
        $actual = & git rev-parse --verify "HEAD:${prefix}" 2>$null
        $exists = $LASTEXITCODE -eq 0
        if ($exists -and $actual -eq $u.tree) {
            Write-Host "Verified $prefix : $actual"
            continue
        }
        if ($Mode -eq 'Verify') { throw "Missing or changed subtree: $prefix" }
        if ($exists -and $Mode -eq 'Import') { throw "Subtree differs from lock: $prefix. Use Update only after reviewing lock changes." }
        if (-not $exists -and (Test-Path -LiteralPath $prefix)) { throw "Untracked path already exists: $prefix" }

        # Fetch only the reviewed immutable revision; never execute upstream code.
        Invoke-Git -Arguments @('fetch','--depth=1','--no-tags','--no-recurse-submodules',$u.url,$u.commit)
        $fetched = (Invoke-Git -Arguments @('rev-parse','FETCH_HEAD')).Trim()
        if ($fetched -ne $u.commit) { throw "Unexpected upstream commit: $prefix" }
        $fetchedTree = (Invoke-Git -Arguments @('rev-parse',"$($u.commit)^{tree}")).Trim()
        if ($fetchedTree -ne $u.tree) { throw "Unexpected upstream tree: $prefix" }
        if ($exists) {
            Invoke-Git -Arguments @('subtree','merge',"--prefix=$prefix",'--squash',$u.commit)
        } else {
            Invoke-Git -Arguments @('subtree','add',"--prefix=$prefix",'--squash',$u.commit)
        }
        $actual = (Invoke-Git -Arguments @('rev-parse',"HEAD:${prefix}")).Trim()
        if ($actual -ne $u.tree) { throw "Imported subtree differs from lock: $prefix. No push performed." }
        Write-Host "Imported and verified $prefix : $actual"
    }
    if ($Push) {
        if ($Mode -eq 'Verify') { throw 'Verify mode cannot push.' }
        if (Invoke-Git -Arguments @('status','--porcelain')) { throw 'Working tree is not clean; refusing push.' }
        # Non-force push only. All six trees must pass before updating remote.
        Invoke-Git -Arguments @('push','origin','HEAD:refs/heads/main')
    }
} finally {
    Pop-Location
}
