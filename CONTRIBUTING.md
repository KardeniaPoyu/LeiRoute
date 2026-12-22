# 参与 LeiRoute

## 报告兼容性

请先用最新版本复现，再通过 [Issues](https://github.com/KardeniaPoyu/LeiRoute/issues/new/choose) 提交。提供 Windows 版本、代理和加速器版本、所选节点来源、面板状态、预期和实际结果。说明问题出现在首次连接、切服、换线还是重启之后。

公开内容请使用虚构数据。不要上传完整日志、真实 IP、账号、订阅地址、安装路径或网络配置。涉及隐私的问题请先去除可识别信息。

## 本地开发

在 Windows x64 上安装 .NET Framework 4.8，运行 `build.cmd`。脚本编译 C# 5 代码和离线测试，输出 `build\LeiRoute.exe` 与 `build\Tests.exe`。本地测试不需要管理员权限，也不会修改路由表。

| 改动 | 入口 | 对应测试 |
| --- | --- | --- |
| 自动识别和切换 | `src/ClientScanner.cs`、`src/Discovery.cs` | `tests/DiscoveryTests.cs`、`tests/WindowsSmoke.cs` |
| 雷神记录与心跳 | `src/Relay.cs` | `tests/RelayTests.cs` |
| 进程事件与筛选 | `src/NetworkEvents.cs`、`src/ActivitySource.cs` | `tests/ProfileTests.cs`、`tests/WindowsSmoke.cs` |
| 网卡识别、冲突与路由生命周期 | `src/Route.cs`、`src/RoutePool.cs` | `tests/RouteTests.cs` |
| 配置、面板与升级 | `src/Profile.cs`、`src/Panel.cs`、`src/Setup.cs` | `tests/ProfileTests.cs`、`tests/CheckSetup.ps1` |

新增识别方式时，请明确授权范围、有效期、进程退出和多节点冲突时的处理方式。用合成样本覆盖成功、失败、过期和切换场景。不得执行用户配置的命令、上传日志或覆盖现有路由。

## 提交更改

1. 从 `main` 新建分支，尽量让一个提交解决一个问题。
2. 运行 `build.cmd`，检查相关文档与测试。界面改动请至少核对 100% 和 150% 缩放。
3. 在 Pull Request 中说明支持范围、实测组合和未验证的情况。普通改动无需修改 `VERSION`。

只有在 GitHub 托管的临时 Windows 运行器中才执行原生路由、回环网络事件和安装测试。路由测试使用文档保留地址，结束时清理测试条目。发布时维护者同步更新 `VERSION`、程序集、清单和 `docs/releases/v版本号.md`。已有标签不会被覆盖。
