param([string]$Tag)
$ErrorActionPreference = 'Stop'
if (!$Tag) {
    $Tag = 'v0.0.0'
    if ((Test-Path .git) -and (Get-Command git -ErrorAction SilentlyContinue)) {
        $latest = git tag --merged HEAD --sort=-version:refname --list 'v*' |
            Where-Object { $_ -cmatch '^v[0-9]+\.[0-9]+\.[0-9]+$' } | Select-Object -First 1
        if ($latest) { $Tag = $latest }
    }
}
if ($Tag -cnotmatch '^v((?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*))(?:-[A-Za-z0-9]+(?:[.-][A-Za-z0-9]+)*)?\z') {
    throw 'Expected vMAJOR.MINOR.PATCH with an optional prerelease suffix.'
}
$version = [version]$Matches[1]
if ($version.Major -gt 255 -or $version.Minor -gt 255 -or $version.Build -gt 65534) {
    throw 'Version exceeds Windows Installer or assembly limits.'
}
return $version
