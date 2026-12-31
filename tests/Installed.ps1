$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:WG_TEST_ENV -ne 'github-hosted') {
    throw 'Only run the installation test on a disposable GitHub-hosted Windows runner.'
}
if ((Get-Service -Name 'WGSplitBroker','WireGuard*' -ErrorAction SilentlyContinue) -or
    (Test-Path "$env:ProgramFiles\WireGuard\wireguard.exe")) { throw 'Expected a clean runner.' }

function Invoke-Msi([string]$Operation, [string]$Path, [string]$Options) {
    $log = Join-Path $env:RUNNER_TEMP 'wg-install.log'
    $process = Start-Process -FilePath "$env:WINDIR\System32\msiexec.exe" -WindowStyle Hidden -PassThru -Wait -ArgumentList "$Operation ""$Path"" /qn /norestart /l*v ""$log"" $Options"
    if ($process.ExitCode -ne 0) {
        Get-Content $log | Select-String 'Return value 3|Error [0-9]+|requires 64-bit' -Context 3,0
        throw "MSI $Operation failed with $($process.ExitCode)."
    }
}

$package = (Resolve-Path 'dist\WGSplit-x64.msi').Path
$wg = Join-Path $env:RUNNER_TEMP 'wireguard-amd64-1.1.1.msi'
Invoke-WebRequest -UseBasicParsing -Uri 'https://download.wireguard.com/windows-client/wireguard-amd64-1.1.1.msi' -OutFile $wg
$signature = Get-AuthenticodeSignature -FilePath $wg
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(^|, )CN=WireGuard LLC(,|$)') {
    throw 'Invalid WireGuard installer signature.'
}
Invoke-Msi '/i' $wg 'DO_NOT_LAUNCH=1'
try {
    Invoke-Msi '/i' $package
    try {
        if ((Get-Service WGSplitBroker).Status -ne 'Running') { throw 'Broker failed to start.' }
        & .\build\WGSplit.Tests.exe --installed
        if ($LASTEXITCODE) { throw 'Tunnel test failed.' }
    } finally { Invoke-Msi '/x' $package }
    if (Get-Service -Name 'WGSplitBroker','WireGuardTunnel$WGSplit-781EC610' -ErrorAction SilentlyContinue) {
        throw 'A service was left behind.'
    }
    if (Test-Path "$env:ProgramFiles\WGSplit\*.dpapi*") { throw 'Session data was left behind.' }
} finally { Invoke-Msi '/x' $wg }
