$ErrorActionPreference = 'Stop'
$archive = 'build\sing-box.zip'
$release = 'sing-box-1.14.13-windows-amd64'
if (!(Test-Path $archive)) {
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/SagerNet/sing-box/releases/download/v1.14.13/$release.zip" -OutFile $archive
}
if ((Get-FileHash $archive).Hash -ne '1F26CDA2C91E9B295CA9D19D593BFA31CC42265638C36DF7C0D24400D22EAB11') {
    throw 'Unexpected sing-box archive.'
}
Expand-Archive -LiteralPath $archive -DestinationPath build\engine -Force
Copy-Item "build\engine\$release\sing-box.exe" build\sing-box.exe -Force
Copy-Item "build\engine\$release\LICENSE" build\sing-box-LICENSE.txt -Force
