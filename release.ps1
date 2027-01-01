[CmdletBinding(SupportsShouldProcess)]
param([ValidateSet('patch','minor','major')][string]$Bump = 'patch')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    function Invoke-ReleaseGit {
        $result = & git @args
        if ($LASTEXITCODE) { throw "Git failed: $args" }
        return $result
    }

    if ((Invoke-ReleaseGit branch --show-current) -ne 'main') { throw 'Switch to main first.' }
    if (Invoke-ReleaseGit status --porcelain) { throw 'Commit your changes before releasing.' }
    $head = Invoke-ReleaseGit rev-parse HEAD
    $refs = Invoke-ReleaseGit ls-remote --refs origin refs/heads/main 'refs/tags/v*'
    if ($refs -notcontains "$head`trefs/heads/main") { throw 'Sync main with origin before releasing.' }
    $versions = foreach ($ref in $refs) {
        if ($ref -cmatch 'refs/tags/v(\d+\.\d+\.\d+)$') { [version]$Matches[1] }
    }
    $last = $versions | Sort-Object -Descending | Select-Object -First 1
    if (!$last) { throw 'No stable version tags on origin.' }
    switch ($Bump) {
        patch { $next = [version]::new($last.Major,$last.Minor,($last.Build + 1)) }
        minor { $next = [version]::new($last.Major,($last.Minor + 1),0) }
        major { $next = [version]::new(($last.Major + 1),0,0) }
    }
    $tag = "v$next"
    & ./tools/BuildVersion.ps1 $tag | Out-Null
    if ($PSCmdlet.ShouldProcess("origin $tag ($head)", 'Publish WG Split via GitHub Actions')) {
        Invoke-ReleaseGit push origin "${head}:refs/tags/$tag"
        Invoke-ReleaseGit fetch origin "refs/tags/$tag`:refs/tags/$tag"
    }
} finally { Pop-Location }
