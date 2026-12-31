# WG Split

[![Windows build](https://github.com/soslandzutcev/wg-clien-split-toneling/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/soslandzutcev/wg-clien-split-toneling/actions/workflows/windows.yml)

WG Split is a Windows desktop client for [WireGuard](https://www.wireguard.com/). Import a client profile, connect from the system tray and switch between saved tunnels without keeping a window open. The official WireGuard for Windows installation handles VPN traffic.

**Preview for Windows 10 and 11 x64.** Each profile supports one IPv4 peer. One tunnel can run at a time. This build uses the routes in your profile and has no separate kill switch or IPv6 filter.

## Install

1. Install [WireGuard for Windows](https://www.wireguard.com/install/) in its default location. WG Split also requires .NET Framework 4.8 or later.
2. Download [WGSplit-x64.msi](https://github.com/soslandzutcev/wg-clien-split-toneling/releases/download/v0.1.0-preview.1/WGSplit-x64.msi) from the [preview release](https://github.com/soslandzutcev/wg-clien-split-toneling/releases/tag/v0.1.0-preview.1). See [all releases](https://github.com/soslandzutcev/wg-clien-split-toneling/releases) for other versions.
3. The MSI is unsigned. Compare the output of `Get-FileHash .\WGSplit-x64.msi` in PowerShell with the SHA-256 checksum attached to the same release.
4. Run `WGSplit-x64.msi` and approve installation of **WG Split Service**. Open **WG Split** from the Start menu using the Windows account that installed it.

## Connect a profile

Choose **Import .conf** and open the complete WireGuard client file supplied by your VPN administrator. Review the endpoint, local address, allowed IPs and DNS servers before choosing **Connect**. If a separate WireGuard tunnel is running, WG Split asks you to disconnect it first.

| Status | Meaning |
| --- | --- |
| Disconnected | WG Split has no active tunnel. |
| Tunnel active | The tunnel service is running. No recent handshake has been observed. An idle peer may be silent. |
| Connected | The peer completed a handshake within the last three minutes. This alone does not verify internet access. |
| Setup required | Install WireGuard for Windows in its default location. |
| Status unavailable | Check that WG Split Service is running and that you are using the installing account. |

### System tray

Left-click the tray icon to open the window. Right-click for the current status, tunnel address and saved profiles.

- Select a profile to connect. Select the checked profile again to disconnect.
- Select a different profile and confirm the switch. Traffic may use the regular network between sessions.
- Use **Manage tunnels…** to review profiles or **Import tunnel from file…** to add one while disconnected.
- **Quit app** closes the desktop process. The service keeps an active tunnel running. Choose **Disconnect** first to stop the VPN.

**Settings** controls launch at sign-in, starting or minimizing to the tray, closing behavior and notifications. Starting the app does not automatically connect a tunnel.

## Profile format and routing

Import a UTF-8 `.conf` file of up to 64 KiB with one `[Interface]` followed by one `[Peer]`. A peer section alone does not contain the client address or private key.

| Section | Required | Optional |
| --- | --- | --- |
| `[Interface]` | `PrivateKey`, `Address` | `DNS`, `ListenPort`, `MTU` |
| `[Peer]` | `PublicKey`, `Endpoint`, `AllowedIPs` | `PresharedKey`, `PersistentKeepalive` |

Use IPv4 CIDR notation for addresses and routes, IPv4 literals for DNS, and a hostname or IPv4 address with a port for the endpoint. IPv6 entries, scripts, `Table` and unknown directives are rejected.

- `AllowedIPs = 0.0.0.0/0` requests a full IPv4 tunnel.
- `AllowedIPs = 10.20.0.0/16, 192.168.50.0/24` requests routes for those two networks. Other traffic, including IPv6, may use another interface.

See [WireGuard for Windows routing and firewall behavior](https://git.zx2c4.com/wireguard-windows/tree/docs/netquirk.md). WG Split does not implement per-app, domain or GeoIP routing.

### Local data and removal

Profiles are encrypted with Windows DPAPI for the current user under `%LOCALAPPDATA%\WGSplit\Profiles`. The service keeps a separately encrypted session copy while a tunnel is active. The original file stays where you imported it. Keep it private and out of version control.

To remove saved profiles, disconnect and choose **Remove** for each one before uninstalling. Quit the app and uninstall **WG Split** from Windows Settings. The separate WireGuard installation, original files and any remaining user profiles are retained.

## Build and test

Run Windows PowerShell 5.1 from the repository root on x64 Windows with .NET Framework 4.8 or later.

```powershell
.\build.ps1
```

The script compiles the desktop client, service and shared library, runs local tests and creates `dist\WGSplit-x64.msi`. It downloads WiX 3.14.1 on the first packaging run and checks the archive's SHA-256 digest. Use `.\build.ps1 -SkipInstaller` to compile and run local tests without downloading WiX. Local tests use generated profiles and leave the network unchanged.

[GitHub Actions](.github/workflows/windows.yml) runs on pushes to `main`, version tags, pull requests and manual dispatch. The installation tests use a disposable Windows runner, the official WireGuard package, two local peers and test routes. They exercise tray startup, service communication, tunnel creation, a WireGuard handshake, profile switching, disconnection and uninstall. A remote peer, internet routing and leak prevention require separate network tests.

### Publishing builds

The workflow uploads the MSI and its SHA-256 checksum as **WG-Split-Windows-x64**. Only a version tag triggers publication to GitHub Releases after the Windows checks pass. Use a tag such as `v0.1.0-preview.1` for a pre-release or `v0.1.0` for a stable release. The release job verifies the checksum and publishes the tested files without rebuilding them.

## Project layout

| Directory | Contents |
| --- | --- |
| [src/Desktop](src/Desktop) | WPF window, tray menu, settings and encrypted profile storage |
| [src/Service](src/Service) | Windows service and WireGuard tunnel lifecycle |
| [src/Core](src/Core) | Profile validation and local named pipe protocol |
| [installer](installer) | WiX package definition and packaging script |
| [tests](tests) | Local checks and isolated installation tests |
