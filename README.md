# WG Split — WireGuard client for Windows

[![Windows build](https://github.com/soslandzutcev/wg-clien-split-toneling/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/soslandzutcev/wg-clien-split-toneling/actions/workflows/windows.yml)

WG Split is a [WireGuard](https://www.wireguard.com/) VPN client for Windows with **country-based split tunneling**. Search for a country, choose **Direct** or **VPN**, and set a default route for destinations that match no rule. Country rules use an offline GeoIP database.

Manage profiles from the desktop or system tray. Starting with v0.6.0, WG Split uses Wintun and the bundled sing-box engine. The engine classifies connections in memory, keeping thousands of country prefixes out of the Windows routing table.

**For Windows 10 and 11 x64.** Each profile supports one IPv4 peer. One tunnel can run at a time. Choose between the routes in your profile and country rules for direct and VPN traffic. There is no independent kill switch.

## Install

1. Check that .NET Framework 4.8 or later is available. The MSI includes the VPN engine. You do not need to install WireGuard for Windows.
2. Download the versioned Windows installer (for example, `WGSplit-v0.6.0-x64.msi`) from the [latest release](https://github.com/soslandzutcev/wg-clien-split-toneling/releases/latest). See [all releases](https://github.com/soslandzutcev/wg-clien-split-toneling/releases) for other versions.
3. Check the release notes for the signing status. Compare the output of `Get-FileHash .\WGSplit-v0.6.0-x64.msi` (substitute the downloaded filename) in PowerShell with the SHA-256 checksum attached to the same release.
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
| TUN active | The virtual interface is running. Check **Settings → TUN diagnostics** for the result of the startup DNS check. |
| Check VPN | The startup DNS check failed. The interface remains active. Check the peer and DNS server or disconnect. |
| Repair required | Repair the WG Split installation to restore the bundled engine. |
| Status unavailable | Check that WG Split Service is running and that you are using the installing account. |

### DNS checks and traffic totals

When the first configured DNS resolver uses WireGuard, WG Split sends a root NS query through the TUN listener at startup. A reply confirms DNS reachability at that point. A resolver that refuses root queries can trigger a warning. Profiles with system or Direct DNS skip this check. See [TUN diagnostics and tests](experiments/tun/README.md) for details.

**VPN + Direct** counts bytes through Wintun in both directions. The compact view shows session totals and speeds averaged over three seconds. **Show details** lists per-profile totals for today, the current month and all time. Traffic that bypasses the adapter, including directly attached LAN traffic, is excluded. Totals from older versions include only the VPN traffic those versions recorded.

The service keeps counters in memory, saving changes about once an hour, near local midnight and at disconnect. Removing a profile clears its saved totals. Live WireGuard handshake timestamps are unavailable.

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

For example, with a local `192.168.1.0/24` LAN, the router at `192.168.1.1` stays direct. A remote `192.168.2.0/24` network can still use the VPN. If both sides use the same address, the local device takes priority. WG Split does not exclude all private addresses. Local traffic stays outside the VPN.

Full IPv4 sessions capture both halves of IPv4 space with local exclusions and block external IPv6 through Windows Firewall. More specific Windows routes can still take precedence. WG Split does not enforce the WireGuard for Windows firewall policy.

### Split tunneling by country

1. Disconnect and select a profile with `AllowedIPs = 0.0.0.0/0` and explicit IPv4 DNS servers.
2. Open **Edit routes**. Choose **VPN** or **Direct** as the default for other destinations.
3. Search for a country by English or Russian name, or by its two-letter code. The search also filters your existing rules. Press the down arrow to open the filtered list or Escape to clear your search.
4. Choose **Direct** or **VPN**, click **Add** and repeat for other countries. Edit a route inline or remove it with **×**.
5. Click **Save rules** and connect. **Use profile routes** removes the country policy for this profile.

For example, set the default to **VPN** and Russia to **Direct** to route Russian addresses directly. For a VPN only for Iceland, set the default to **Direct** and Iceland to **VPN**. The rule editor uses the bundled [server-country IPv4 database](https://github.com/sapics/ip-location-db/tree/3d58ec6a6d9ce765dc7bb017f8e5d655232f4c3a/server-country) under [PDDL](https://opendatacommons.org/licenses/pddl/1-0/). Existing RU profiles keep their original list until you save new rules. The editor allows up to 150,000 exception prefixes.

The TUN engine handles captured traffic for all applications, including Direct connections. Explicit country IP rules take priority over country domain suffixes observed by the managed DNS resolver. The first configured DNS resolver is used. It stays local on a directly attached subnet and otherwise uses WireGuard. External IPv6 unicast is blocked during a country session. This requires Windows Firewall and a Wi-Fi, Ethernet or Bluetooth PAN route to the peer. DNS caches, encrypted DNS, shared IPs, existing routes and inaccurate country data can affect the path. There is no independent kill switch during startup, switching or a failure.

### Local data and removal

Profiles are encrypted with Windows DPAPI for the current user under `%LOCALAPPDATA%\WGSplit\Profiles`. The service passes the session configuration to sing-box over its standard input. The original file stays where you imported it. Keep it private and out of version control.

Choose **Show details → Remove** to delete a saved profile and its traffic totals. When connected with several profiles, select which one to remove. Removing the active profile asks for confirmation before disconnecting. Removing another profile leaves the tunnel running. Quit the app and uninstall **WG Split** from Windows Settings. Original files, remaining user profiles and any independent installation of WireGuard for Windows are retained.

## Publish a release

Push your changes to `main`. Open [Actions → Windows client](https://github.com/soslandzutcev/wg-clien-split-toneling/actions/workflows/windows.yml) and choose **Run workflow** on **main**. Select **patch**, **minor** or **major**. Check **Publish to GitHub Releases after tests** to publish, or leave it unchecked to preview the version and test the installer without creating a tag.

GitHub calculates the next version from the highest stable tag. After tests pass, the release job creates a tag on the tested commit and publishes the MSI and SHA-256 checksum. Existing tags cannot be overwritten.

A tag push also works directly. The tag supplies the numeric version for the desktop app, service, core library, manifest and MSI. Settings reads the assembly version. The runner checks installed versions against the tag before publication. Prerelease suffixes only affect the release name and channel. Use a distinct numeric version for each installable upgrade.

For a local preview use `.\build.ps1 -Tag v0.6.0`. Without a tag the build uses the highest reachable stable tag or 0.0.0 when no tags are available.

## Build and test

Run Windows PowerShell 5.1 from the repository root on x64 Windows with .NET Framework 4.8 or later.

```powershell
.\build.ps1
```

The script compiles the desktop client, service and shared library, runs local tests and creates `dist\WGSplit-x64.msi`. It downloads and verifies a pinned country dataset for offline use. The build verifies the pinned [sing-box 1.14.13 archive](https://github.com/SagerNet/sing-box/releases/tag/v1.14.13) using SHA-256. The MSI includes the original executable, license and notices. It also downloads WiX 3.14.1 on the first packaging run and checks the archive's SHA-256 digest. Use `.\build.ps1 -SkipInstaller` to compile and run local tests without downloading WiX. Local tests use generated profiles and leave the network unchanged.

[GitHub Actions](.github/workflows/windows.yml) tests the installed client on disposable Windows runners. Tests cover tray startup, service communication, WireGuard TCP and UDP, Windows DNS, an offline peer, switching, cleanup and upgrades from earlier stable and TUN preview versions. The [routing lab](experiments/tun/README.md) checks both directions of country routing.

### Publishing builds

The workflow uploads the MSI and its SHA-256 checksum as **WG-Split-Windows-x64**. Publication requires a manual run with publishing enabled or a version tag push. Use a tag such as `v0.2.0-preview.1` for a pre-release or `v0.2.0` for a stable release. The release job verifies the checksum and publishes the tested installer as `WGSplit-<tag>-x64.msi` alongside a matching `.msi.sha256` file without rebuilding it.

## Code signing policy

Check the release notes for the signing status of each MSI. The [release workflow](.github/workflows/windows.yml) supports optional [SignPath](https://signpath.org/) signing for future version tags. Enrollment and certificate approval are pending prerequisites. A checksum verifies file integrity against the release. It does not establish a publisher identity.

The repository owner [soslandzutcev](https://github.com/soslandzutcev) maintains the code, reviews contributions and is responsible for approving signing requests. The [setup guide](installer/Signing.md) describes the approval and signature checks.

### Privacy

WG Split does not collect usage analytics. Update checks contact GitHub for public release metadata, exposing the request IP address to GitHub. No VPN configuration, keys or traffic statistics are included. Connecting sends traffic according to the selected routes and uses the configured VPN peer and DNS resolvers. Windows may resolve the endpoint hostname before connection. Country lookup is local. Profiles and private keys must stay out of build artifacts and signing requests.

## License

WG Split source code is available under the [MIT License](LICENSE). The separate sing-box executable is distributed under GPLv3 or later. See the [bundled notice](installer/sing-box-NOTICE.txt), [corresponding source archive](https://github.com/SagerNet/sing-box/archive/refs/tags/v1.14.13.tar.gz) and [upstream build files](https://github.com/SagerNet/sing-box/tree/v1.14.13). The [country dataset](https://github.com/sapics/ip-location-db/tree/3d58ec6a6d9ce765dc7bb017f8e5d655232f4c3a/server-country) is distributed under [PDDL 1.0](https://opendatacommons.org/licenses/pddl/1.0/).

## Project layout

| Directory | Contents |
| --- | --- |
| [src/Desktop](src/Desktop) | WPF window, tray menu, settings and encrypted profile storage |
| [src/Service](src/Service) | TUN supervision, routing configuration, DNS diagnostics and IPv6 protection |
| [src/Core](src/Core) | Routing policy, profile validation and local named pipe protocol |
| [installer](installer) | WiX package definition and packaging script |
| [tests](tests) | Local checks and isolated installation tests |
