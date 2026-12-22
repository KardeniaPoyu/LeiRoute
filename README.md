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

**默认自动识别。** 安装一次，登录自启。打开代理和加速器的顺序不限，切换区服、线路或支持的客户端时无需重选网卡、程序和 IP。

<p align="center">
  <img src="docs/panel-v1.2.png" width="560" alt="LeiRoute 首次使用界面，自动识别到 TUN 网卡与加速器">
</p>

## 快速开始

1. 在 Windows 10 / 11 x64 上打开 [LeiRoute.exe](https://github.com/KardeniaPoyu/LeiRoute/releases/latest/download/LeiRoute.exe)。需要 .NET Framework 4.8 和当前账户的管理员权限。
2. 点击 **安装并启用**，确认一次 Windows 管理员提示。完成后可以关闭面板。
3. 照常打开 TUN，选择游戏并开始加速。面板会显示识别到的网卡、加速器和直连节点数量。实际延迟请在游戏内查看。

**从旧版升级**　v1.0 用户点击 **升级并应用**。v1.1 用户点击 **启用自动识别**，或在 **高级设置** 里沿用原配置升级。请在对局结束后操作。

## 自动识别范围

| 对象 | 判断依据 |
| --- | --- |
| TUN 网卡 | 检查虚拟网卡、名称或驱动描述、连接状态与 IPv4 默认路由。可识别 `neko-tun`、`Mihomo`、`Meta`、`singbox_tun`、`xray_tun` 等。 |
| 雷神 | 优先读取客户端的加速成功记录和有效心跳。游戏、区服和节点地址无需预设。 |
| 网易 UU、迅游、奇游、海豚、腾讯加速器 | 根据候选进程名和安装位置或产品信息识别客户端，再从持续的高端口 UDP 通信判断节点。 |
| 其他游戏加速器 | 可尝试匹配 Windows 安装记录中的主程序。产品名称需明确包含游戏加速器类别，运行路径和程序的产品信息也要匹配。 |

如果无法自动识别，可在 **高级设置** 中指定 TUN 网卡、加速器程序和目标端口，或填写最多 8 个公网 IPv4。详见 [识别规则与排障](docs/guide.md)。

> [!IMPORTANT]
> 直连按目标 IP 对整台电脑生效。其他应用访问同一 IP 时也会直连。进程识别有误判和漏判的可能。多个加速器同时产生符合条件的进程流量时，自动模式会暂缓分流。

## 兼容性

- 需要物理 Wi-Fi 或以太网的 IPv4 默认网关。仅开启系统代理、IPv6 节点和完全由驱动代发的流量不在自动识别范围内。
- 已在 NekoBox 与雷神环境验证识别结果。Windows 测试覆盖示例客户端的发现与退出、TCP / UDP 事件、路由创建与清理、安装和升级。其余品牌提供识别规则，尚未逐款实机验证。

## 工作原理

LeiRoute 每隔约 4 秒检查节点和 Windows 路由。只有当 TUN 正在接管目标地址时，才会为它添加一条经物理网卡的临时 `/32` 路由。节点变化后，程序只清理自己创建的条目。遇到其他 VPN 或专用路由冲突时，保留现有设置。

- 不修改代理配置、DNS、防火墙或默认网关，不安装网络驱动。
- 自动模式和指定进程模式按需使用 Windows 网络事件中的连接信息，不读取数据包内容。设置保存在本机，不上传日志或遥测。
- 如需移除程序，打开 `LeiRoute.exe` 点击 **高级设置 → 卸载**。关闭面板本身不会停止分流。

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
