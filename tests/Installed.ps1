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
Invoke-Msi '/i' $package 'NOSTART=1'
try {
    if (!(Test-Path "$env:ProgramFiles\WGSplit\wireguard.dll") -or (Test-Path "$env:ProgramFiles\WireGuard\wireguard.exe")) { throw 'Standalone install failed.' }
    if ((Get-Service WGSplitBroker).Status -ne 'Stopped') { throw 'NOSTART ignored' }
    if (Get-Process -Name WGSplit -ErrorAction SilentlyContinue) { throw 'Silent installation launched the desktop app.' }
    if ($env:REQUIRE_SIGNATURE -eq 'true') {
        $publisher = (Get-AuthenticodeSignature $package).SignerCertificate.Thumbprint
        foreach ($file in 'WGSplit.exe','WGSplitBroker.exe','WGSplit.Core.dll') {
            $signature = Get-AuthenticodeSignature "$env:ProgramFiles\WGSplit\$file"
            if (!$publisher -or $signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
                $signature.SignerCertificate.Thumbprint -ne $publisher) { throw "Invalid signature on $file" }
        }
        $driver = Get-FileHash "$env:ProgramFiles\WGSplit\wireguard.dll"
        if ($driver.Hash -ne (Get-FileHash build\wireguard.dll).Hash) { throw 'WireGuardNT changed during signing.' }
    }
    Start-Service WGSplitBroker
    if ((Get-Service WGSplitBroker).Status -ne 'Running') { throw 'Broker failed to start.' }
    $prefs = New-Item -Path "HKCU:\Software\WGSplit\Desktop" -Force
    New-ItemProperty -Path $prefs.PSPath -Name Hidden -Value 1 -PropertyType DWord -Force | Out-Null
    $desktop = Start-Process -FilePath "$env:ProgramFiles\WGSplit\WGSplit.exe" -WindowStyle Hidden -PassThru
    try {
        Start-Sleep -Seconds 6
        if ($desktop.HasExited) { throw "Tray application exited during startup." }
        $counters = Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "Name='WGSplit' OR Name='WGSplitBroker'"
        $privateBytes = ($counters | Measure-Object -Property WorkingSetPrivate -Sum).Sum
        if ($counters.Count -eq 2) {
            Write-Host ("Idle private working set, tray plus broker (one sample): {0:N1} MiB" -f ($privateBytes / 1MB))
        }
    } finally {
        if (!$desktop.HasExited) { Stop-Process -Id $desktop.Id -Force }
    }
    & .\build\WGSplit.Tests.exe --installed
    if ($LASTEXITCODE) { throw 'Tunnel test failed.' }
    if (Get-NetRoute -AddressFamily IPv4 | Where-Object { $_.RouteMetric -eq 347 -and $_.DestinationPrefix -like "198.18.*" }) {
        throw "A benchmark route was left behind."
    }
} finally { Invoke-Msi '/x' $package }
if (Get-Service -Name 'WGSplitBroker','WireGuardTunnel$WGSplit-781EC610' -ErrorAction SilentlyContinue) {
    throw 'A service was left behind.'
}
if (Test-Path "$env:ProgramFiles\WGSplit\*.dpapi*") { throw 'Session data was left behind.' }
if (Test-Path "$env:ProgramFiles\WGSplit\wireguard.dll") { throw 'Driver library was left behind.' }
if (Get-NetAdapter -Name 'WGSplit-781EC610' -ErrorAction SilentlyContinue) { throw 'Tunnel adapter was left behind.' }
