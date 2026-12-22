<p align="center">
  <img src="docs/logo.svg" alt="" width="84" height="84">
</p>
<h1 align="center">LeiRoute</h1>
<p align="center"><strong>Use a game accelerator alongside a TUN proxy on Windows.</strong></p>

<p align="center">
  <a href="https://github.com/KardeniaPoyu/LeiRoute/releases/latest"><img src="https://img.shields.io/github/v/release/KardeniaPoyu/LeiRoute?color=00796b" alt="Latest release"></a>
  <a href="https://github.com/KardeniaPoyu/LeiRoute/actions/workflows/release.yml"><img src="https://img.shields.io/github/actions/workflow/status/KardeniaPoyu/LeiRoute/release.yml?branch=main&amp;label=build" alt="Build and release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078d4" alt="Windows 10 and 11 x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-006859" alt="MIT license"></a>
</p>
<p align="center">
  <strong><a href="https://github.com/KardeniaPoyu/LeiRoute/releases/latest/download/LeiRoute.exe">Download for Windows</a></strong> ·
  <a href="https://github.com/KardeniaPoyu/LeiRoute/releases">Releases</a> ·
  <a href="https://github.com/KardeniaPoyu/LeiRoute/issues">Report an issue</a> ·
  <a href="README.md">简体中文</a>
</p>

A system-wide TUN proxy can send game accelerator traffic through a second relay. LeiRoute identifies the accelerator’s relay addresses and routes them through your physical network adapter. Other destinations keep their existing routes.

**Automatic detection is on by default.** The monitor starts when you sign in and follows changes to the active TUN, game accelerator and relay. Either client can start first.

<p align="center">
  <img src="docs/panel-v1.2.png" width="560" alt="First launch with a TUN adapter and game accelerator detected automatically">
</p>

## Quick start

1. Download [LeiRoute.exe](https://github.com/KardeniaPoyu/LeiRoute/releases/latest/download/LeiRoute.exe). You need Windows 10 or 11 x64, .NET Framework 4.8 and an administrator account. The binary is unsigned. [Releases](https://github.com/KardeniaPoyu/LeiRoute/releases) include SHA-256 checksums.
2. Click **安装并启用** (Install and enable) and approve the Windows prompt. You can close the panel.
3. Enable TUN mode and start game acceleration as usual. The panel shows the adapter, accelerator and number of direct destinations. Check latency in the game.

**Upgrading** · v1.0 users can click **升级并应用** (Upgrade and apply). v1.1 users can click **启用自动识别** (Enable auto-detection) or upgrade with their existing configuration under **高级设置** (Advanced settings). Avoid changing routes during a match.

## Automatic detection

| Component | How detection works |
| --- | --- |
| TUN | Checks for an active virtual adapter with a complete IPv4 default route and a recognized name or driver description. Examples include `neko-tun`, `Mihomo`, `Meta`, `singbox_tun` and `xray_tun`. |
| LeiGod | Prefers a successful acceleration record and a matching heartbeat. No game or region list is required. |
| NetEase UU, Xunyou, Qiyou, Haitun and Tencent | Checks a candidate process name against its installation directory or product metadata. Sustained high-port UDP traffic identifies potential relay IPs. |
| Other clients | Can recognize a registered main executable if its Chinese product title explicitly indicates a game accelerator and the running path and file metadata match. |

Windows tests cover a demonstration client, local UDP/TCP traffic, host route lifetimes, installation and upgrades. Detection was checked with NekoBox and LeiGod. The other accelerator products have not been individually field-tested. Driver-only relays, IPv6 and HTTP proxies without TUN are outside the automatic mode’s scope.

> [!IMPORTANT]
> Routes apply to the entire PC. Other applications contacting the same IP also use the physical adapter. Process detection can miss or misidentify targets. Simultaneous matches from different activity-based clients pause automatic routing.

## Advanced settings

Open **高级设置** if detection fails. Select the virtual adapter by name or choose one of the following options.

- **指定进程** · Select up to four trusted executables. By default the monitor follows UDP ports 1024 and above except 8080 and 8443. Enter specific comma-separated ports to restrict both UDP and TCP to those ports.
- **雷神日志** · Use only LeiGod session logs.
- **固定 IP** · Enter up to eight public IPv4 addresses. They remain active even if the accelerator exits, as long as the selected tunnel handles those destinations.

To remove the scheduled task and local configuration, choose **高级设置 → 卸载** (Advanced settings → Uninstall).

## How it works

The monitor checks targets roughly every four seconds. It maintains up to eight temporary IPv4 host routes, renewing them while needed and removing only routes it created. A route expires after 150 seconds without renewal. The monitor never changes your default gateway, DNS, proxy settings or firewall.

Automatic mode reads local installation records and candidate process metadata. Windows send events are filtered by the relevant accelerator processes. LeiRoute does not read packet contents, upload logs, collect telemetry or install drivers. Configuration, including selected paths and fixed IPs, stays under `%ProgramFiles%\LeiRoute`.

## Build and test

Run in a Windows x64 command prompt with .NET Framework 4.8 installed. No NuGet restore is required.

```bat
git clone https://github.com/KardeniaPoyu/LeiRoute.git
cd LeiRoute
build.cmd
```

The build runs offline tests and writes `build\LeiRoute.exe`. See [Contributing](CONTRIBUTING.md) for reporting and test guidance. Please omit raw client logs, IPs and account information from public reports.

[MIT License](LICENSE) · Independent community project. No affiliation with the named products.
