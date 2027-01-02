# WG Split — WireGuard client for Windows

> **Experimental TUN branch** · [Preview instructions and limits](experiments/tun/README.md). This build uses sing-box with Wintun. The sections below describe the stable WireGuardNT client.

[![Windows build](https://github.com/soslandzutcev/wg-clien-split-toneling/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/soslandzutcev/wg-clien-split-toneling/actions/workflows/windows.yml)

WG Split is a [WireGuard](https://www.wireguard.com/) VPN client for Windows with **country-based split tunneling**. Search for a country, choose **Direct** or **VPN**, and set a default route for destinations that match no rule. Country rules use an offline GeoIP database.

Manage profiles from the desktop or system tray. Windows selects the outgoing interface before traffic reaches the tunnel. WG Split Service controls the bundled WireGuardNT adapter directly.

**For Windows 10 and 11 x64.** Each profile supports one IPv4 peer. One tunnel can run at a time. Choose between the routes in your profile and country rules for direct and VPN traffic. There is no independent kill switch.

## Install

1. Check that .NET Framework 4.8 or later is available. Starting with v0.3.0, the MSI includes WireGuardNT. You do not need to install WireGuard for Windows.
2. Download the versioned Windows installer (for example, `WGSplit-v0.5.2-x64.msi`) from the [latest release](https://github.com/soslandzutcev/wg-clien-split-toneling/releases/latest). See [all releases](https://github.com/soslandzutcev/wg-clien-split-toneling/releases) for other versions.
3. Check the release notes for the signing status. Compare the output of `Get-FileHash .\WGSplit-v0.5.2-x64.msi` (substitute the downloaded filename) in PowerShell with the SHA-256 checksum attached to the same release.
4. Run the downloaded MSI and approve installation of **WG Split Service**. Leave **Launch WG Split** checked and click **Finish** to start the app, or clear it and open the app later from the Start menu. Launching the app does not connect a VPN. Silent installation does not launch the desktop app.

## Updates

From v0.5.0, the desktop app checks GitHub Releases automatically every 72 hours, including while running in the tray. If the app is closed, an overdue check runs at the next launch. **Settings → Updates → Check now** works at any time and starts a new three-day interval. The last check time and latest known stable version are saved per Windows user.

A green dot beside **Settings** indicates an available update. Open **Settings → Updates** and choose **Download** to fetch the x64 MSI. The app checks its name, size and GitHub SHA-256 digest and applies Windows attachment policies. Choose **Install update** and confirm. Starting with v0.5.2, the prompt asks permission to disconnect an active VPN. Traffic can use your regular connection until you reconnect. In v0.5.0 and v0.5.1, disconnect manually before clicking **Install update**. The app verifies the file again, opens Windows Installer and exits. Normal Windows prompts still apply. The upgrade keeps saved profiles. Earlier versions require a manual MSI upgrade first.

## Connect a profile

The compact window shows the current profile, VPN status and connection button. Choose **Show details** to access profiles, country routing and tunnel details. With no saved profile, this section opens automatically.

- Choose **Import .conf** to open a complete WireGuard client file.
- Choose **Add manually** to name a profile and paste a configuration or use **Insert template**. Remove the leading `#` on any optional settings you fill in. Choose **Save profile**. Keep the keys private. The editor displays them as plain text.

Review the endpoint, local address, allowed IPs and DNS servers before choosing **Connect**. If a separate WireGuard tunnel is running, WG Split asks you to disconnect it first.

| Status | Meaning |
| --- | --- |
| Disconnected | WG Split has no active tunnel. |
| Tunnel active | The tunnel service is running. No recent handshake has been observed. An idle peer may be silent. |
| Connected | The peer completed a handshake within the last three minutes. This alone does not verify internet access. |
| Repair required | Repair the WG Split installation to restore the bundled library. |
| Status unavailable | Check that WG Split Service is running and that you are using the installing account. |

### VPN traffic

The compact window shows received (↓) and sent (↑) bytes for the current VPN session. Below each counter, the transfer rate in bytes per second uses a rolling three-second average. After a connection or window restore, the rate uses the available samples until three seconds have elapsed. **Show details** lists both directions for today, the current calendar month and all time for the selected profile. Units are decimal (1 MB = 1,000,000 bytes). These are WireGuardNT peer counters. They exclude direct traffic and may include tunnel overhead.

The visible window updates once per second while connected. The service keeps totals in memory even when the desktop app closes. It saves changed totals approximately hourly, near local midnight and at session end. A crash can lose the latest interval. Traffic around midnight is attributed to the day of the sample. Tracking starts with v0.4.0.

Each profile has one DPAPI-protected record scoped to the installing account under `HKLM\SOFTWARE\WGSplit\Usage`. Removing a profile clears its record. Reimporting creates a new profile with zero totals.

### System tray

Left-click the tray icon to open the window. Right-click for the current status, tunnel address and saved profiles.

- Select a profile to connect. Select the checked profile again to disconnect.
- Select a different profile to switch immediately. Traffic may use the regular network between sessions.
- Use **Manage tunnels…** to review profiles and **Import tunnel from file…** or **Add manually…** to add one even while connected. Saving a profile keeps your current tunnel active.
- **Quit app** closes the desktop process. The service keeps an active tunnel running. Select the checked profile first to stop the VPN.

**Settings** controls launch at sign-in, starting or minimizing to the tray, closing behavior and notifications. Starting the app does not automatically connect a tunnel.

## Profile format and routing

Import a UTF-8 `.conf` file of up to 64 KiB with one `[Interface]` followed by one `[Peer]`. A peer section alone does not contain the client address or private key.

| Section | Required | Optional |
| --- | --- | --- |
| `[Interface]` | `PrivateKey`, `Address` | `DNS`, `ListenPort`, `MTU` |
| `[Peer]` | `PublicKey`, `Endpoint`, `AllowedIPs` | `PresharedKey`, `PersistentKeepalive` |

Use IPv4 CIDR notation for addresses and routes, IPv4 literals for DNS, and a hostname or IPv4 address with a port for the endpoint. The common pair `AllowedIPs = 0.0.0.0/0, ::/0` is saved as an IPv4 default with external IPv6 blocked during the session. Other IPv6 entries, scripts, `Table` and unknown directives are rejected.

- `AllowedIPs = 0.0.0.0/0` requests a full IPv4 tunnel.
- `AllowedIPs = 10.20.0.0/16, 192.168.50.0/24` requests routes for those two networks. Other traffic, including IPv6, may use another interface.

### Local networks

At connection time WG Split detects directly attached IPv4 subnets on active Wi-Fi, Ethernet and Bluetooth PAN adapters. Windows routes those destinations locally, including when a profile contains an overlapping subnet or host route. This applies to profile routes and both country defaults. Reconnect after changing local networks to refresh the exclusions.

For example, with a local `192.168.1.0/24` LAN, the router at `192.168.1.1` stays direct. A remote `192.168.2.0/24` network can still use the VPN. If both sides use the same address, the local device takes priority. WG Split does not exclude all private addresses. Local traffic is outside the VPN and its byte counters.

Full IPv4 sessions use two /1 routes and block external IPv6 through Windows Firewall. More specific Windows routes can still take precedence. WG Split does not enforce the WireGuard for Windows firewall policy.

### Split tunneling by country

1. Disconnect and select a profile with `AllowedIPs = 0.0.0.0/0` and explicit IPv4 DNS servers.
2. Open **Edit routes**. Choose **VPN** or **Direct** as the default for other destinations.
3. Search for a country by English or Russian name, or by its two-letter code. The search also filters your existing rules. Press the down arrow to open the filtered list or Escape to clear your search.
4. Choose **Direct** or **VPN**, click **Add** and repeat for other countries. Edit a route inline or remove it with **×**.
5. Click **Save rules** and connect. **Use profile routes** removes the country policy for this profile.

For example, set the default to **VPN** and Russia to **Direct** to route Russian addresses directly. For a VPN only for Iceland, set the default to **Direct** and Iceland to **VPN**. The rule editor uses the bundled [server-country IPv4 database](https://github.com/sapics/ip-location-db/tree/3d58ec6a6d9ce765dc7bb017f8e5d655232f4c3a/server-country) under [PDDL](https://opendatacommons.org/licenses/pddl/1-0/). Existing RU profiles keep their original list until you save new rules. The editor allows up to 150,000 exception prefixes.

Windows applies routes to all processes. Explicit country IP rules take priority over country domain suffixes observed by the managed DNS resolver. A configured DNS server on a directly attached subnet is reached locally. Other configured DNS servers stay on the VPN. External IPv6 unicast is blocked during a country session. This requires Windows Firewall, a Wi-Fi, Ethernet or Bluetooth PAN gateway and free TCP and UDP port 53 on loopback. DNS caches, encrypted DNS, shared IPs, existing routes and inaccurate country data can affect the path. There is no independent kill switch during startup, switching or a failure.

### Local data and removal

Profiles are encrypted with Windows DPAPI for the current user under `%LOCALAPPDATA%\WGSplit\Profiles`. The service passes the session configuration to WireGuardNT in memory. The original file stays where you imported it. Keep it private and out of version control.

Choose **Show details → Remove** to delete a saved profile and its traffic totals. When connected with several profiles, select which one to remove. Removing the active profile asks for confirmation before disconnecting. Removing another profile leaves the tunnel running. Quit the app and uninstall **WG Split** from Windows Settings. Original files, remaining user profiles and any independent installation of WireGuard for Windows are retained.

## Publish a release

Push your changes to `main`. Open [Actions → Windows client](https://github.com/soslandzutcev/wg-clien-split-toneling/actions/workflows/windows.yml) and choose **Run workflow** on **main**. Select **patch**, **minor** or **major**. Check **Publish to GitHub Releases after tests** to publish, or leave it unchecked to preview the version and test the installer without creating a tag.

GitHub calculates the next version from the highest stable tag. After tests pass, the release job creates a tag on the tested commit and publishes the MSI and SHA-256 checksum. Existing tags cannot be overwritten.

A tag push also works directly. The tag supplies the numeric version for the desktop app, service, core library, manifest and MSI. Settings reads the assembly version. The runner checks installed versions against the tag before publication. Prerelease suffixes only affect the release name and channel. Use a distinct numeric version for each installable upgrade.

For a local preview use `.\build.ps1 -Tag v0.5.4`. Without a tag the build uses the highest reachable stable tag or 0.0.0 when no tags are available.

## Build and test

Run Windows PowerShell 5.1 from the repository root on x64 Windows with .NET Framework 4.8 or later.

```powershell
.\build.ps1
```

The script compiles the desktop client, service and shared library, runs local tests and creates `dist\WGSplit-x64.msi`. It downloads and verifies a pinned country dataset for offline use. The build checks the [WireGuardNT 1.1 archive](https://download.wireguard.com/wireguard-nt/wireguard-nt-1.1.zip) SHA-256 and the DLL publisher signature. The MSI installs the unmodified x64 library and its license (WireGuardNT-LICENSE.txt). It also downloads WiX 3.14.1 on the first packaging run and checks the archive's SHA-256 digest. Use `.\build.ps1 -SkipInstaller` to compile and run local tests without downloading WiX. Local tests use generated profiles and leave the network unchanged.

[GitHub Actions](.github/workflows/windows.yml) runs on pushes to `main`, version tags, pull requests and manual dispatch. The installation tests use a disposable Windows runner, the standalone MSI, two local WireGuardNT peers and test routes. They exercise tray startup, service communication, tunnel creation, a WireGuard handshake, profile switching, route staging, disconnection and uninstall. Upstream push builds also test an MSI upgrade from v0.5.0 on the disposable runner. A remote peer, internet routing and leak prevention require separate network tests.

### Publishing builds

The workflow uploads the MSI and its SHA-256 checksum as **WG-Split-Windows-x64**. Publication requires a manual run with publishing enabled or a version tag push. Use a tag such as `v0.2.0-preview.1` for a pre-release or `v0.2.0` for a stable release. The release job verifies the checksum and publishes the tested installer as `WGSplit-<tag>-x64.msi` alongside a matching `.msi.sha256` file without rebuilding it.

## Code signing policy

Current releases through v0.5.3 are unsigned. The [release workflow](.github/workflows/windows.yml) supports optional [SignPath](https://signpath.org/) signing for future version tags. Enrollment and certificate approval are pending prerequisites. A checksum verifies file integrity against the release. It does not establish a publisher identity.

The repository owner [soslandzutcev](https://github.com/soslandzutcev) maintains the code, reviews contributions and is responsible for approving signing requests. The [setup guide](installer/Signing.md) describes the approval and signature checks.

### Privacy

WG Split does not collect usage analytics. Update checks contact GitHub for public release metadata, exposing the request IP address to GitHub. No VPN configuration, keys or traffic statistics are included. Connecting sends traffic according to the selected routes and uses the configured VPN peer and DNS resolvers. Windows may resolve the endpoint hostname before connection. Country lookup is local. Profiles and private keys must stay out of build artifacts and signing requests.

## License

WG Split source code is available under the [MIT License](LICENSE). The prebuilt WireGuardNT library retains its own license bundled in the MSI. The [country dataset](https://github.com/sapics/ip-location-db/tree/3d58ec6a6d9ce765dc7bb017f8e5d655232f4c3a/server-country) is distributed under [PDDL 1.0](https://opendatacommons.org/licenses/pddl/1.0/).

## Project layout

| Directory | Contents |
| --- | --- |
| [src/Desktop](src/Desktop) | WPF window, tray menu, settings and encrypted profile storage |
| [src/Service](src/Service) | Traffic controller, direct routes, DNS, IPv6 protection and WireGuard lifecycle |
| [src/Core](src/Core) | Routing policy, profile validation and local named pipe protocol |
| [installer](installer) | WiX package definition and packaging script |
| [tests](tests) | Local checks and isolated installation tests |
