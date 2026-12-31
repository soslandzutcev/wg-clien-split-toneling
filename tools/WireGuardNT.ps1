$ErrorActionPreference = 'Stop'
$archive = 'build\nt.zip'
$hash = 'DCEB30A9BC4BE48CCE0F74160FC88A585A2C2627366E8F846FC6658F9038DACE'
if (!(Test-Path $archive)) {
    Invoke-WebRequest -UseBasicParsing -Uri 'https://download.wireguard.com/wireguard-nt/wireguard-nt-1.1.zip' -OutFile $archive
}
if ((Get-FileHash $archive -Algorithm SHA256).Hash -ne $hash) { throw 'Unexpected WireGuardNT archive.' }
Expand-Archive $archive -DestinationPath build\nt -Force
$library = 'build\nt\wireguard-nt\bin\amd64\wireguard.dll'
$signature = Get-AuthenticodeSignature $library
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^|, )CN=WireGuard LLC(,|$)') {
    throw 'Invalid WireGuardNT signature.'
}
Copy-Item $library build\wireguard.dll -Force
Copy-Item build\nt\wireguard-nt\LICENSE.txt build\WireGuardNT-LICENSE.txt -Force
