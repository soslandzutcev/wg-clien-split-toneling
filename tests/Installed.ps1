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
    if ($env:BUILD_TAG) {
        $expected = ($env:BUILD_TAG -split '-',2)[0].Substring(1)
        $windowsInstaller = New-Object -ComObject WindowsInstaller.Installer
        $database = $windowsInstaller.OpenDatabase($package, 0)
        $query = $database.OpenView("SELECT ``Value`` FROM ``Property`` WHERE ``Property``='ProductVersion'")
        $query.Execute()
        if ($query.Fetch().StringData(1) -ne $expected) { throw "MSI version differs from $expected." }
        $query.Close()
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($query)
        [void][Runtime.InteropServices.Marshal]::ReleaseComObject($database)
        foreach ($file in 'WGSplit.exe','WGSplitBroker.exe','WGSplit.Core.dll') {
            $binary = Get-Item "$env:ProgramFiles\WGSplit\$file"
            if ($binary.VersionInfo.FileVersion -ne "$expected.0" -or
                [Reflection.AssemblyName]::GetAssemblyName($binary.FullName).Version.ToString() -ne "$expected.0") {
                throw "Version mismatch in $file for $expected."
            }
        }
    }
    if ((Test-Path "$env:ProgramFiles\WGSplit\wireguard.dll") -or (Test-Path "$env:ProgramFiles\WireGuard\wireguard.exe")) { throw 'Standalone install failed.' }
    if ((Get-Service WGSplitBroker).Status -ne 'Stopped') { throw 'NOSTART ignored' }
    if (Get-Process -Name WGSplit -ErrorAction SilentlyContinue) { throw 'Silent installation launched the desktop app.' }
    if ($env:REQUIRE_SIGNATURE -eq 'true') {
        $publisher = (Get-AuthenticodeSignature $package).SignerCertificate.Thumbprint
        foreach ($file in 'WGSplit.exe','WGSplitBroker.exe','WGSplit.Core.dll') {
            $signature = Get-AuthenticodeSignature "$env:ProgramFiles\WGSplit\$file"
            if (!$publisher -or $signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
                $signature.SignerCertificate.Thumbprint -ne $publisher) { throw "Invalid signature on $file" }
        }
    }
    if ((Get-FileHash "$env:ProgramFiles\WGSplit\sing-box.exe").Hash -ne (Get-FileHash build\sing-box.exe).Hash) { throw 'TUN engine changed.' }
    Start-Service WGSplitBroker
    if ((Get-Service WGSplitBroker).Status -ne 'Running') { throw 'Broker failed to start.' }
    $prefs = New-Item -Path "HKCU:\Software\WGSplit\Desktop" -Force
    New-ItemProperty -Path $prefs.PSPath -Name Hidden -Value 1 -PropertyType DWord -Force | Out-Null
    # Exercise the timer without contacting GitHub during this tray smoke test.
    $lastCheck = [DateTime]::UtcNow.Ticks
    New-ItemProperty -Path $prefs.PSPath -Name UpdateCheckedUtc -Value $lastCheck -PropertyType QWord -Force | Out-Null
    $desktop = Start-Process -FilePath "$env:ProgramFiles\WGSplit\WGSplit.exe" -WindowStyle Hidden -PassThru
    try {
        Start-Sleep -Seconds 6
        if ($desktop.HasExited) { throw "Tray application exited during startup." }
        if ((Get-ItemPropertyValue $prefs.PSPath UpdateCheckedUtc) -ne $lastCheck) { throw 'Unexpected early update check.' }
        $counters = Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "Name='WGSplit' OR Name='WGSplitBroker'"
        $privateBytes = ($counters | Measure-Object -Property WorkingSetPrivate -Sum).Sum
        if ($counters.Count -eq 2) {
            Write-Host ("Idle private working set, tray plus broker (one sample): {0:N1} MiB" -f ($privateBytes / 1MB))
        }
    } finally {
        if (!$desktop.HasExited) { Stop-Process -Id $desktop.Id -Force }
    }
    # Keep runner traffic on the existing gateway while the installed service
    # creates real /1 routes. Leave 198.18.0.0/15 for the disposable peer.
    $gateway = Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' |
        Sort-Object { $_.RouteMetric + $_.InterfaceMetric } | Select-Object -First 1
    $guards = @()
    try {
        foreach ($prefix in '0.0.0.0/2','64.0.0.0/2','128.0.0.0/2','192.0.0.0/6','196.0.0.0/7',
                 '198.0.0.0/12','198.16.0.0/15','198.20.0.0/14','198.24.0.0/13','198.32.0.0/11',
                 '198.64.0.0/10','198.128.0.0/9','199.0.0.0/8','200.0.0.0/5','208.0.0.0/4') {
            $guards += New-NetRoute -DestinationPrefix $prefix -InterfaceIndex $gateway.InterfaceIndex `
                -NextHop $gateway.NextHop -PolicyStore ActiveStore
        }
        & .\build\WGSplit.Tests.exe --installed
        if ($LASTEXITCODE) { throw 'Tunnel test failed.' }
    } finally {
        foreach ($guard in $guards) { Remove-NetRoute -InputObject $guard -Confirm:$false }
    }
    if (Get-NetRoute -AddressFamily IPv4 | Where-Object { $_.RouteMetric -eq 347 -and $_.DestinationPrefix -like "198.18.*" }) {
        throw "A benchmark route was left behind."
    }
} finally { Invoke-Msi '/x' $package }
if (Get-Service -Name 'WGSplitBroker','WireGuardTunnel$WGSplit-781EC610' -ErrorAction SilentlyContinue) {
    throw 'A service was left behind.'
}
if (Test-Path "$env:ProgramFiles\WGSplit\*.dpapi*") { throw 'Session data was left behind.' }
if (Get-Process -Name sing-box -ErrorAction SilentlyContinue) { throw 'Engine was left running.' }
if (Test-Path "$env:ProgramFiles\WGSplit\sing-box.exe") { throw 'Engine was left behind.' }
if (Test-Path "$env:ProgramFiles\WGSplit\wireguard.dll") { throw 'Driver library was left behind.' }
if (Get-NetAdapter -Name 'WGSplit-TUN' -ErrorAction SilentlyContinue) { throw 'Tunnel adapter was left behind.' }

# Run upgrades only on disposable upstream runners. Untagged CI builds can
# share the last stable version, so skip equal or newer baselines.
function Test-InstallerUpgrade([string]$Tag, [string]$Digest) {
    $expected = (Get-Item build\WGSplit.exe).VersionInfo.FileVersion
    $previous = ($Tag -split '-',2)[0].Substring(1) + '.0'
    if ([version]$expected -le [version]$previous) { return }
    $name = "WGSplit-$Tag-x64.msi"
    $old = Join-Path $env:RUNNER_TEMP $name
    $url = "https://github.com/$env:GITHUB_REPOSITORY/releases/download/$Tag/$name"
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $old
    if ((Get-FileHash $old -Algorithm SHA256).Hash -ne $Digest) {
        throw 'Unexpected previous installer.'
    }
    Invoke-Msi '/i' $old 'NOSTART=1'
    $exe = "$env:ProgramFiles\WGSplit\WGSplit.exe"
    if ((Get-Item $exe).VersionInfo.FileVersion -ne $previous) { throw 'Old version missing.' }
    $profileDir = Join-Path $env:LOCALAPPDATA 'WGSplit\Profiles'
    New-Item -ItemType Directory -Force -Path $profileDir | Out-Null
    $sample = Join-Path $profileDir ("{0:N}.profile" -f [Guid]::NewGuid())
    Set-Content -LiteralPath $sample -Value 'upgrade-test' -Encoding ASCII
    Invoke-Msi '/i' $package 'NOSTART=1'
    try {
        if (Test-Path "$env:ProgramFiles\WGSplit\wireguard.dll") { throw 'Legacy engine remained after upgrade.' }
        if ((Get-FileHash "$env:ProgramFiles\WGSplit\sing-box.exe").Hash -ne (Get-FileHash build\sing-box.exe).Hash) {
            throw 'Unexpected engine after upgrade.'
        }
        if ((Get-Item $exe).VersionInfo.FileVersion -ne $expected) { throw 'MSI upgrade failed.' }
        if ((Get-Content -LiteralPath $sample) -ne 'upgrade-test') { throw 'Local profile changed.' }
        if ((Get-ItemPropertyValue $prefs.PSPath Hidden) -ne 1) { throw 'Desktop preferences changed.' }
        Start-Service WGSplitBroker
        Write-Host "Upgrade from $Tag to $expected preserved profile files and settings."
    } finally { Invoke-Msi '/x' $package }
}

if ($env:GITHUB_EVENT_NAME -in 'push','workflow_dispatch' -and $env:GITHUB_REPOSITORY_ID -eq '1519400590') {
    Test-InstallerUpgrade 'v0.5.0' 'BDD40D0CC85B71B5A7184ECA6FCEDEC2D8BDB7618BFE4C5B9B9E7FD2A467BFD0'
    Test-InstallerUpgrade 'v0.5.4' 'E900063EFDF6EB29D525681159490FE7F145247A8BE085CF07E3657CEE68824E'
    Test-InstallerUpgrade 'v0.5.7-tun.2' '3A62BFD3F63B9FD2611DE94455E67ADF4B8340C7EEA917B70EDB46BD4FA533C8'
}
