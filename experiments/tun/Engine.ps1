function Get-CountryPrefixes([string]$Code) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead((Resolve-Path build/countries.bin)))
    try {
        $count = $reader.ReadInt32()
        for ($i = 0; $i -lt $count; $i++) {
            $name = $reader.ReadString()
            $size = $reader.ReadInt32()
            if ($name -ne $Code) {
                $reader.BaseStream.Position += 5 * $size
                continue
            }
            $prefixes = for ($j = 0; $j -lt $size; $j++) {
                $bytes = $reader.ReadBytes(4)
                [array]::Reverse($bytes)
                $address = [ipaddress]::new($bytes)
                "$address/$($reader.ReadByte())"
            }
            return $prefixes
        }
        throw "Unknown country $Code"
    } finally { $reader.Dispose() }
}

function New-LabKey {
    $pair = & $engine generate wg-keypair
    if ($LASTEXITCODE -or $pair.Count -ne 2) { throw 'Key generation failed' }
    $key = @{ private = $pair[0].Split(' ')[-1]; public = $pair[1].Split(' ')[-1] }
    return $key
}

function New-Endpoint($LocalKey, $RemoteKey, [int]$Side) {
    $other = 3 - $Side
    $endpoint = @{
        type = 'wireguard'; tag = 'wg'; system = $false
        address = @("10.91.0.$Side/32"); listen_port = 51830 + $Side
        private_key = $LocalKey.private
        peers = @(@{
            address = '127.0.0.1'; port = 51830 + $other
            public_key = $RemoteKey.public; allowed_ips = @('0.0.0.0/0')
        })
    }
    return $endpoint
}

function New-LabConfig($Endpoint, [string[]]$Prefixes, [bool]$Reverse = $false) {
    $config = @{
        log = @{ level = 'warn'; disabled = $false }
        endpoints = @($Endpoint)
        outbounds = @(@{ type = 'direct'; tag = 'direct' })
    }
    # Distinct loopback receivers attest which process handled the payload.
    $direct = @{ action = 'route'; outbound = 'direct'; override_address = '127.0.0.1'; override_port = 29301 }
    if (!$Prefixes) {
        $direct.override_port = 29302
        $config.route = @{ rules = @($direct) }
        return $config
    }
    $config.inbounds = @(@{
        type = 'tun'; tag = 'capture'; interface_name = 'WGSplitLab'
        address = @('172.30.91.1/30'); stack = 'gvisor'; dns_mode = 'disabled'
        auto_route = $true; route_address = @('198.18.0.0/15')
    }, @{
        type = 'socks'; tag = 'policy-probe'; listen = '127.0.0.1'; listen_port = 29303
    })
    $vpn = @{ action = 'route'; outbound = 'wg' }
    $match, $fallback = if ($Reverse) { $vpn, $direct } else { $direct, $vpn }
    # Add a synthetic range so the TUN test requires no route to a public address.
    $match.ip_cidr = @($Prefixes) + '198.18.0.0/16'
    $config.route = @{ rules = @($match, $fallback) }
    return $config
}

function Start-LabEngine([string]$Name, $Config) {
    $path = Join-Path $lab "$Name.json"
    $Config | ConvertTo-Json -Depth 15 -Compress | Set-Content -LiteralPath $path -Encoding utf8NoBOM
    & $engine check -c $path
    if ($LASTEXITCODE) { throw "Invalid $Name configuration" }
    $process = Start-Process -FilePath $engine -ArgumentList "run -c ""$path""" -WindowStyle Hidden -PassThru
    return $process
}
