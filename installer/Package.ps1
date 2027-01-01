param([Parameter(Mandatory)][version]$ProductVersion)
$ErrorActionPreference = 'Stop'
$wix = Join-Path (Get-Location) 'build\wix'
$archive = 'build\wix.zip'
if (!(Test-Path $archive)) {
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/wixtoolset/wix3/releases/download/wix3141rtm/wix314-binaries.zip' -OutFile $archive
}
$expected = '6AC824E1642D6F7277D0ED7EA09411A508F6116BA6FAE0AA5F2C7DAA2FF43D31'
if ((Get-FileHash $archive -Algorithm SHA256).Hash -ne $expected) { throw 'WiX package checksum mismatch.' }
if (!(Test-Path "$wix\light.exe")) { Expand-Archive -LiteralPath $archive -DestinationPath $wix -Force }
& "$wix\candle.exe" -nologo -arch x64 "-dProductVersion=$ProductVersion" -out build\Product.wixobj installer\Product.wxs
if ($LASTEXITCODE) { throw 'WiX compiler failed.' }
& "$wix\light.exe" -nologo -cultures:en-us -ext "$wix\WixUIExtension.dll" -ext "$wix\WixNetFxExtension.dll" -spdb -out dist\WGSplit-x64.msi build\Product.wixobj
if ($LASTEXITCODE) { throw 'MSI linker failed.' }
Get-FileHash dist\WGSplit-x64.msi
