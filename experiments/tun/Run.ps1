param([switch]$SkipBaseline)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:LAB_HOST -ne 'github-hosted' -or !$IsWindows) {
    throw 'Only run on a disposable GitHub-hosted Windows runner.'
}
. "$PSScriptRoot/Engine.ps1"
. "$PSScriptRoot/Measure.ps1"
$lab = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString('N')))
$archive = Join-Path $lab 'engine.zip'
$uri = 'https://github.com/SagerNet/sing-box/releases/download/v1.14.13/sing-box-1.14.13-windows-amd64.zip'
Invoke-WebRequest -Uri $uri -OutFile $archive
if ((Get-FileHash $archive).Hash -ne '1f26cda2c91e9b295ca9d19d593bfa31cc42265638c36df7c0d24400d22eab11') {
    throw 'Unexpected engine archive'
}
Expand-Archive $archive -DestinationPath $lab.FullName
$engine = (Get-ChildItem $lab -Recurse -Filter sing-box.exe).FullName
& $engine version
$ru = Get-CountryPrefixes RU
if ($ru.Count -ne 11872) { throw 'Unexpected RU prefix count' }

function Test-LabPath([string]$Address, [int]$Receiver, [switch]$Socks) {
    $sink = [Net.Sockets.TcpListener]::new([ipaddress]::Loopback, $Receiver)
    $socket = [Net.Sockets.TcpClient]::new()
    $socket.ReceiveTimeout = 8000
    $connection = $null
    try {
        $sink.Start()
        if ($Socks) {
            $socket.Connect('127.0.0.1',29303)
            $stream = $socket.GetStream()
            $stream.Write([byte[]](5,1,0))
            if ($stream.ReadByte() -ne 5 -or $stream.ReadByte() -ne 0) { throw 'SOCKS negotiation failed' }
            $stream.Write([byte[]](@(5,1,0,1) + ([ipaddress]$Address).GetAddressBytes() + @(0,80)))
            $reply = [byte[]]::new(10)
            $stream.ReadExactly($reply)
            if ($reply[1] -ne 0 -or $reply[3] -ne 1) { throw 'SOCKS routing failed' }
        } else {
            if (!(Find-NetRoute -RemoteIPAddress $Address | Where-Object InterfaceAlias -eq 'WGSplitLab')) {
                throw 'Expected test traffic to enter the lab adapter'
            }
            if (!$socket.ConnectAsync($Address,80).Wait(6000)) { throw 'TUN connect timed out' }
            $stream = $socket.GetStream()
        }
        $nonce = [guid]::NewGuid().ToByteArray()
        $stream.Write($nonce)
        $accept = $sink.AcceptTcpClientAsync()
        if (!$accept.Wait(8000)) { throw "No connection to $Receiver for $Address" }
        $connection = $accept.Result
        $connection.ReceiveTimeout = 5000
        $received = [byte[]]::new(16)
        $connection.GetStream().ReadExactly($received)
        $connection.GetStream().Write($received)
        $stream.ReadExactly($received)
        if ([guid]::new($received) -ne [guid]::new($nonce)) { throw 'Payload mismatch' }
        Write-Host "Verified TCP $Address -> $Receiver (SOCKS=$Socks)"
        if (!$Socks) {
            $pathName = if ($Receiver -eq 29301) { 'Direct' } else { 'WireGuard' }
            Measure-LabTransfer $stream $connection.GetStream() $client "$pathName upload"
            Measure-LabTransfer $connection.GetStream() $stream $client "$pathName download"
        }
    } finally {
        if ($connection) { $connection.Dispose() }
        $socket.Dispose()
        $sink.Stop()
    }
}

$clientKey = New-LabKey
$peerKey = New-LabKey
$peer = $null
$baseline = @(Get-NetRoute -AddressFamily IPv4).Count
try {
    $peer = Start-LabEngine peer (New-LabConfig (New-Endpoint $peerKey $clientKey 2))
    foreach ($reverse in $false,$true) {
        $config = New-LabConfig (New-Endpoint $clientKey $peerKey 1) $ru $reverse
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $client = Start-LabEngine client $config
        try {
            do {
                Start-Sleep -Milliseconds 250
                if ($client.HasExited -or $peer.HasExited) { throw 'Lab engine exited' }
                if ($clock.Elapsed.TotalSeconds -gt 20) { throw 'TUN startup timeout' }
            } until (Get-NetRoute -DestinationPrefix '198.18.0.0/15' -InterfaceAlias WGSplitLab -ErrorAction SilentlyContinue)
            $delta = @(Get-NetRoute -AddressFamily IPv4).Count - $baseline
            Write-Host "RU=$($ru.Count) reverse=$reverse startup=$($clock.ElapsedMilliseconds) ms IPv4 route delta=$delta"
            if ($delta -gt 20) { throw 'Too many system routes' }
            Measure-LabIdle $client
            $matched,$other = if ($reverse) { 29302,29301 } else { 29301,29302 }
            Test-LabPath '198.18.1.1' $matched
            Test-LabPath '198.19.1.1' $other
            Test-LabDatagram '198.18.1.1' $matched
            Test-LabDatagram '198.19.1.1' $other
            Test-LabPath '2.26.8.12' $matched -Socks
            Test-LabPath '203.0.113.1' $other -Socks
        } finally {
            if (!$client.HasExited) { $client.Kill(); $client.WaitForExit() }
        }
        Start-Sleep -Seconds 2
        if (Get-NetRoute -InterfaceAlias WGSplitLab -ErrorAction SilentlyContinue) { throw 'Stale TUN routes' }
    }
} finally {
    if ($peer -and !$peer.HasExited) { $peer.Kill(); $peer.WaitForExit() }
    foreach ($file in 'client.json','peer.json') {
        Remove-Item -LiteralPath (Join-Path $lab $file) -Force -ErrorAction SilentlyContinue
    }
}

if ($SkipBaseline) { return }

# Run last so the bulk notification backlog cannot affect the TUN measurements.
$info = [Diagnostics.ProcessStartInfo]::new((Resolve-Path build/WGSplit.Tests.exe).Path,'--route-baseline')
$info.UseShellExecute = $false
$info.RedirectStandardInput = $true
$info.RedirectStandardOutput = $true
$control = [Diagnostics.Process]::Start($info)
try {
    $ready = $control.StandardOutput.ReadLineAsync()
    if (!$ready.Wait(60000) -or $ready.Result -ne 'Ready') { throw 'Baseline failed to stage routes' }
    $active = @(Get-NetRoute -AddressFamily IPv4 -RouteMetric 347 | Where-Object DestinationPrefix -like '198.18.*').Count
    Write-Host "Baseline OS routes=$active"
    if ($active -ne $ru.Count) { throw 'Unexpected route count' }
    Measure-LabIdle $control
} finally {
    if (!$control.HasExited) { $control.StandardInput.Close() }
    if (!$control.WaitForExit(60000) -or $control.ExitCode) { throw 'Baseline failed to exit cleanly' }
}
if (Get-NetRoute -AddressFamily IPv4 -RouteMetric 347 -ErrorAction SilentlyContinue |
        Where-Object DestinationPrefix -like '198.18.*') { throw 'Baseline route cleanup failed' }
