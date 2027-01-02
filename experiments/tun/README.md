# TUN routing experiment

This branch tests a single TUN backend for full VPN, subnet-only VPN and country routing. The preview MSI includes the engine as a separate program. Stable releases use the main branch. The experiment is isolated in [TUN routing lab](../../.github/workflows/tun-lab.yml). The Windows client workflow runs the installed tests and the scoped lab on pushes to `experiment/tun-diagnostics`.

## Trying the preview

Disconnect and quit WG Split, then install the preview MSI. It replaces the existing client. Use a test machine. To return to an older release, uninstall this preview before installing the stable MSI.

1. Connect your IPv4 profile. Check **Settings → TUN diagnostics**. The first configured DNS server is used. The service selects the peer's outgoing adapter before starting Wintun. Reconnect if the network changes.
2. When the resolver uses WireGuard, the client asks for the DNS root name servers through the TUN listener. A reply is evidence of DNS reachability at startup only. Direct DNS and system DNS skip the check. A timeout or refusal can indicate a resolver policy, network problem or unreachable peer. The VPN stays active so you can inspect the status and disconnect.
3. Compare a profile without country rules and one with **RU Direct** and **Other VPN**. The engine classifies IP prefixes in memory. Encrypted DNS and shared IPs limit suffix matching. There is no separate kill switch, GeoSite catalog or FakeIP mode in this preview.

The diagnostic panel uses fixed error categories. WG Split never writes raw engine output to the panel or a log file.

## Architecture

The lab reads RU prefixes from the same packed database used by WG Split. A standalone [sing-box](https://github.com/SagerNet/sing-box/releases/tag/v1.14.13) process handles a TUN adapter, in-memory CIDR rules and a userspace WireGuard endpoint. A second process terminates WireGuard locally. This lets us keep the C# desktop and evaluate a Go networking engine separately. The runner verifies the pinned archive digest. The preview bundles the unmodified GPL-licensed executable with its notices and a link to the corresponding source. WG Split source in this repository uses MIT.

The design follows the separation between [TUN ingress](https://wiki.metacubex.one/en/config/inbound/tun/) and [traffic rules](https://wiki.metacubex.one/en/config/rules/) used by Mihomo. [Wintun](https://www.wintun.net/) provides IP packet access. The engine performs flow handling and chooses the outbound path. Direct connections therefore incur processing costs too.

## Installed tests

The MSI test exercises a single subnet, a full IPv4 profile and RU Direct. A disposable peer on the same host forwards TCP, UDP and DNS to loopback receivers. Tests cover loopback and the local Ethernet address, a unique Windows DNS lookup, a missing peer and service cleanup. Temporary, more specific routes protect runner connectivity outside the benchmark block. These tests do not verify a remote Internet peer, NAT traversal or a particular desktop network.

## What the scoped lab tests prove

- The TUN captures only the benchmark block 198.18.0.0/15. Its first half is appended to the country rule. The other half takes the default path. No default route or system DNS setting is replaced.
- Distinct loopback receivers attest which process delivered each TCP and UDP payload. A random nonce must make the round trip. Both policy directions are tested.
- A local SOCKS5 input sends numeric RU and control destinations through the same rules without DNS or public traffic. The engine redirects delivery to the local test receivers. The RU probe tests policy matching separately from TUN capture.
- The lab counts Windows routes, checks cleanup, samples process CPU over ten idle seconds and measures 32 MiB transfers with per-block SHA-256 verification. CPU percentages use one logical processor as 100%. Service host counters can include other services. An unavailable service is not a zero measurement.

## Limits

Local transfers include loopback, the peer, test code and integrity checks. They do not predict Internet speed or power usage. Windows Server may lack the Windows Connection Manager service that showed high CPU on the desktop. Repeat on a Windows 10/11 VM before drawing conclusions about that service.

The generated keys exist only on the disposable runner. The lab accepts no user profiles. The preview passes configuration over stdin and supervises the engine in a Windows job. It uses on-link exclusions and keeps the IPv6 firewall guard for full IPv4 profiles. The preview shows interface readiness. Peer handshake and VPN-only traffic counters are unavailable.
The control runs last on the same VM. It stages the same number of synthetic /32 routes inside 198.18.0.0/15 with the current DirectRoutes implementation and samples the same service hosts. Running it last avoids carrying its route notification backlog into the TUN measurements. This isolates the cost of staging many routes, without connecting a production VPN.
