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

The monitor starts when you sign in. In either automatic mode, it follows relay changes when you switch games, regions or servers.

<p align="center">
  <img src="docs/panel-v1.1.png" width="560" alt="Example of the Chinese control panel with the process source selected">
</p>

## Quick start

1. Download [LeiRoute.exe](https://github.com/KardeniaPoyu/LeiRoute/releases/latest/download/LeiRoute.exe). You need Windows 10 or 11 x64, .NET Framework 4.8 and an administrator account. The binary is unsigned. [Releases](https://github.com/KardeniaPoyu/LeiRoute/releases) include SHA-256 checksums.
2. Turn on TUN mode in your proxy client. In **TUN 网卡**, keep automatic detection or select the virtual adapter by its actual Windows name.
3. Choose one source below, then click **安装并启用** (Install and enable). Approve the Windows prompt and start your accelerator.

| Source in the Chinese UI | When to use it | What to enter |
| --- | --- | --- |
| 加速器进程 · Process | Your accelerator sends traffic from an identifiable executable | Use **添加程序** to select up to four executables. Leave the port field empty for UDP ports 1024 and above except 8080 and 8443. Enter specific comma-separated ports to restrict both UDP and TCP to those ports. |
| 雷神日志 · LeiGod logs | You run the LeiGod Windows client | No extra configuration. A successful acceleration record and a matching heartbeat identify the current relay across games and regions. |
| 固定 IP · Fixed addresses | You already know the relay addresses | Enter 1–8 public IPv4 addresses separated by commas or newlines. These rules stay active while the selected TUN handles the destination, even after you exit the accelerator. |

**自动分流已生效** means LeiRoute installed a route. **节点已直连** means Windows already routes the target directly. You can close the panel once configured. To upgrade from v1.0, choose **升级并应用**. To remove the scheduled task and local settings, open the executable and choose **卸载**.

> [!IMPORTANT]
> The routes apply to the entire PC. Any other application contacting the same IP will also use the physical adapter. Process detection is a heuristic. Select only trusted accelerator executables and narrow the ports when possible.

## Compatibility

- Recognized adapter names include `neko-tun`, `Mihomo`, `Meta`, `singbox_tun` and `xray_tun`. Custom names are supported. Routing depends on the Windows adapter and route layout, not the frontend name.
- LeiRoute supports one IPv4 TUN default route or complete sets of two /1, four /2 or eight /3 routes on a single adapter. It needs a physical Wi-Fi or Ethernet gateway. Conflicting routes are left untouched.
- The process source uses Windows network send events. It looks for sustained traffic and retires idle targets. Driver-only relays, IPv6, HTTP proxies without TUN and shared service processes may not work reliably.
- Log and route detection have been checked with NekoBox and LeiGod. Windows CI verifies UDP and TCP event handling on loopback. Other third-party accelerator clients have not been individually tested.

## How it works

The monitor checks targets roughly every four seconds. It maintains up to eight temporary IPv4 host routes, renewing them while needed and removing only routes it created. A route expires after 150 seconds without renewal. The monitor never changes your default gateway, DNS, proxy settings or firewall.

The process source filters network event metadata by the selected programs. LeiRoute does not read packet contents, upload logs, collect telemetry or install drivers. Configuration, including selected paths and fixed IPs, stays under `%ProgramFiles%\LeiRoute`.

## Build and test

Run in a Windows x64 command prompt with .NET Framework 4.8 installed. No NuGet restore is required.

```bat
git clone https://github.com/KardeniaPoyu/LeiRoute.git
cd LeiRoute
build.cmd
```

The build runs offline tests and writes `build\LeiRoute.exe`. See [Contributing](CONTRIBUTING.md) for reporting and test guidance. Please omit raw client logs, IPs and account information from public reports.

[MIT License](LICENSE) · Independent community project. No affiliation with the named products.
