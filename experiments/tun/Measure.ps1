function Test-LabDatagram([string]$Address, [int]$Receiver) {
    $sink = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([ipaddress]::Loopback,$Receiver))
    $source = [Net.Sockets.UdpClient]::new()
    try {
        $source.Client.ReceiveTimeout = $sink.Client.ReceiveTimeout = 5000
        $data = [guid]::NewGuid().ToByteArray()
        $source.Connect($Address, 9001)
        [void]$source.Send($data, $data.Length)
        $sender = [Net.IPEndPoint]::new([ipaddress]::Any,0)
        $message = $sink.Receive([ref]$sender)
        [void]$sink.Send($message,$message.Length,$sender)
        $echo = $source.Receive([ref]$sender)
        if ([guid]::new($echo) -ne [guid]::new($data)) { throw 'UDP payload mismatch' }
        Write-Host "Verified UDP $Address -> $Receiver"
    } finally {
        $source.Dispose()
        $sink.Dispose()
    }
}

function Measure-LabIdle($EngineProcess) {
    $processes = @($EngineProcess)
    foreach ($name in 'Wcmsvc','netprofm') {
        $service = Get-CimInstance Win32_Service -Filter "Name='$name'"
        if (!$service.ProcessId) { Write-Host "$name unavailable"; continue }
        $processes += Get-Process -Id $service.ProcessId
        Write-Host "$name PID $($service.ProcessId)"
    }
    $start = @{}
    foreach ($proc in $processes) {
        $start[$proc.Id] = $proc.TotalProcessorTime.TotalMilliseconds
    }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Start-Sleep -Seconds 10
    foreach ($proc in $processes) {
        $proc.Refresh()
        $time = $proc.TotalProcessorTime.TotalMilliseconds - $start[$proc.Id]
        $cpu = [math]::Round(100 * $time / $clock.Elapsed.TotalMilliseconds, 2)
        $mem = [math]::Round($proc.WorkingSet64 / 1MB, 1)
        Write-Host "CPU idle $($proc.ProcessName) PID $($proc.Id) $cpu percent of one core, $mem MiB working set"
    }
}

function Measure-LabTransfer($Sender, $Receiver, $EngineProcess, [string]$Label) {
    $buffer = [Security.Cryptography.RandomNumberGenerator]::GetBytes(1MB)
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($buffer))
    $received = [byte[]]::new(1MB)
    $Sender.WriteTimeout = 10000
    $Receiver.ReadTimeout = 10000
    $start = $EngineProcess.TotalProcessorTime.TotalMilliseconds
    $clock = [Diagnostics.Stopwatch]::StartNew()
    for ($i=0; $i -lt 32; $i++) {
        $write = $Sender.WriteAsync($buffer,0,$buffer.Length)
        $Receiver.ReadExactly($received)
        if (!$write.Wait(10000)) { throw 'Write timeout' }
        if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($received)) -ne $hash) {
            throw 'Transfer corruption'
        }
    }
    $clock.Stop()
    $EngineProcess.Refresh()
    $cpu = [math]::Round(($EngineProcess.TotalProcessorTime.TotalMilliseconds - $start) / 32, 2)
    $rate = [math]::Round(32 / $clock.Elapsed.TotalSeconds, 1)
    Write-Host "$Label $rate MiB/s, client CPU $cpu ms/MiB"
}
