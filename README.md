<p align="center">
  <img src="docs/logo.svg" alt="" width="84" height="84">
</p>
<h1 align="center">LeiRoute</h1>
<p align="center"><strong>让游戏加速器和 TUN 代理在 Windows 上一起工作。</strong></p>

<p align="center">
  <a href="https://github.com/KardeniaPoyu/LeiRoute/releases/latest"><img src="https://img.shields.io/github/v/release/KardeniaPoyu/LeiRoute?color=00796b" alt="Latest release"></a>
  <a href="https://github.com/KardeniaPoyu/LeiRoute/actions/workflows/release.yml"><img src="https://img.shields.io/github/actions/workflow/status/KardeniaPoyu/LeiRoute/release.yml?branch=main&amp;label=build" alt="Build and release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078d4" alt="Windows 10 and 11 x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-006859" alt="MIT license"></a>
</p>
<p align="center">
  <strong><a href="https://github.com/KardeniaPoyu/LeiRoute/releases/latest/download/LeiRoute.exe">下载 Windows 版</a></strong> ·
  <a href="https://github.com/KardeniaPoyu/LeiRoute/releases">更新日志</a> ·
  <a href="docs/guide.md">使用指南</a> ·
  <a href="https://github.com/KardeniaPoyu/LeiRoute/issues">反馈问题</a> ·
  <a href="README.en.md">English</a>
</p>

开启 TUN 后，游戏加速器发往中转节点的流量也可能走代理，多绕一程。LeiRoute 会让这些节点通过 Wi-Fi 或有线网卡直连，其他目的地址沿用原来的路由。

**安装一次，登录自启。** 切换区服或线路时，自动模式会跟随新节点。你可以继续用原来的代理、加速器和游戏客户端。

<p align="center">
  <img src="docs/panel-v1.1.png" width="560" alt="LeiRoute 控制面板示例，选择 TUN 网卡和加速器进程">
</p>

## 快速开始

1. 在 Windows 10 / 11 x64 上打开 [LeiRoute.exe](https://github.com/KardeniaPoyu/LeiRoute/releases/latest/download/LeiRoute.exe)。需要 .NET Framework 4.8 和当前账户的管理员权限。
2. 打开代理的 TUN 模式。保留「自动识别常用 TUN 网卡」，或从下拉列表选择代理使用的虚拟网卡。
3. 按下表选择一种节点来源，点击 **安装并启用**。在加速器里开始加速，回到面板查看状态。

| 你在用什么 | 节点来源 | 首次设置 |
| --- | --- | --- |
| UU、迅游、奇游等其他加速器 | **加速器进程** | 添加负责收发流量的 `.exe`。默认跟随持续通信的高端口 UDP，已知中转端口时可指定 TCP / UDP 端口。 |
| 雷神 Windows 客户端 | **雷神日志** | 直接开始加速。按成功记录与心跳识别当前节点，无需填写游戏、区服或 IP。 |
| 已知节点地址，或进程无法识别 | **固定 IP** | 填写 1–8 个公网 IPv4，用换行或逗号分隔。地址变化后需要手动更新。 |

面板显示 **自动分流已生效** 或 **节点已直连** 后即可关闭。实际延迟请在游戏内查看。从 v1.0 升级时，打开新版点击 **升级并应用**，无需先卸载。

> [!IMPORTANT]
> 直连规则按目标 IP 对整台电脑生效。其他应用访问同一 IP 时也会直连。进程模式根据通信特征推断节点，可能漏判或误判。只选择你信任的加速器程序。

## 兼容性

| 组件 | 支持范围 |
| --- | --- |
| TUN 代理 | 可识别 `neko-tun`、`Mihomo`、`Meta`、`singbox_tun`、`xray_tun` 等常见名称，也可指定自定义网卡。 |
| 游戏与区服 | 不维护游戏、地区或节点白名单。是否生效取决于能否识别真实的中转 IPv4。 |
| 网络 | 支持物理 Wi-Fi / 以太网出口和常见的完整 IPv4 默认路由。最多同时管理 8 个节点。 |
| 验证范围 | 已在 NekoBox 与雷神环境核对日志和路由识别。进程模式通过 Windows 本地 UDP / TCP 测试，尚未逐款实测上述其他加速器。 |

仅使用系统代理、IPv6 节点、完全由驱动转发的流量，或没有可用物理默认网关的环境，可能无法使用。详见 [兼容条件与排障](docs/guide.md)。

## 工作原理

LeiRoute 每隔约 4 秒检查节点和 Windows 路由。只有当 TUN 正在接管目标地址时，才会为它添加一条经物理网卡的临时 `/32` 路由。节点变化后，程序只清理自己创建的条目。遇到其他 VPN 或专用路由冲突时，保留现有设置。

- 不修改代理配置、DNS、防火墙或默认网关，不安装网络驱动。
- 进程模式使用 Windows 网络事件中的连接信息，不读取数据包内容。设置保存在本机，不上传日志或遥测。
- 如需移除程序，打开 `LeiRoute.exe` 点击 **卸载**。关闭面板本身不会停止分流。

## 从源码构建

在 Windows x64 命令提示符中运行以下命令。使用系统自带的 .NET Framework C# 编译器，无需 NuGet。

```bat
git clone https://github.com/KardeniaPoyu/LeiRoute.git
cd LeiRoute
build.cmd
```

构建脚本会执行离线测试，输出 `build\LeiRoute.exe`。发布文件未签名，可在 [Releases](https://github.com/KardeniaPoyu/LeiRoute/releases) 下载 SHA-256 校验文件。

## 参与项目

欢迎提交兼容性报告、修复或新的节点识别方式。请先阅读 [贡献指南](CONTRIBUTING.md)，提交问题时不要附原始日志、订阅链接或真实节点地址。

[MIT License](LICENSE) · LeiRoute 是独立社区项目，与所提及的游戏、加速器和代理客户端无隶属关系。
