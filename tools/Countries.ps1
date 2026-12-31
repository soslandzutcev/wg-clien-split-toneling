$expected = '24BFA9F2094F7C1FA41A921E4F6F71A167E3A645C4CEAFDCF807B2F956D1A426'
$ref = '3d58ec6a6d9ce765dc7bb017f8e5d655232f4c3a'
$path = 'build\countries.csv'
if (!(Test-Path $path) -or (Get-FileHash $path).Hash -ne $expected) {
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest -UseBasicParsing -Uri "https://raw.githubusercontent.com/sapics/ip-location-db/$ref/server-country/server-country-ipv4.csv" -OutFile $path
}
if ((Get-FileHash $path).Hash -ne $expected) { throw 'Country list checksum mismatch.' }
Invoke-Compiler /target:exe /out:build\PackCountries.exe tools\PackCountries.cs
& .\build\PackCountries.exe
if ($LASTEXITCODE) { throw 'Cannot prepare country data.' }
