using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("LeiRoute")]
[assembly: AssemblyProduct("LeiRoute")]
[assembly: AssemblyDescription("游戏加速器与 TUN 代理分流工具")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]
[assembly: ComVisible(false)]
namespace LeiRoute {
    internal static class Program {
        [STAThread]
        static int Main(string[] args) {
            if (args.Length == 1 && args[0] == "--monitor") {
                if (!Setup.TrustedLocation || !Setup.Elevated) return 5;
                return Watch();
            }
            if ((args.Length == 3 && args[0] == "--install") || (args.Length == 2 && args[0] == "--uninstall")) {
                try {
                    if (!Setup.Elevated || WindowsIdentity.GetCurrent().User.Value != args[1]) return 5;
                    Setup.Configure(args[0] == "--install", args.Length == 3 ? Profile.Decode(args[2]) : null);
                    return 0;
                } catch (Exception e) {
                    MessageBox.Show("未能完成设置。\n" + e.Message, "LeiRoute", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }
            }
            if (args.Length != 0) return 2;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Panel());
            return 0;
        }

        static DateTime written = DateTime.MinValue;
        static string previous = "";
        static string StatusLabel(string input) {
            if (String.IsNullOrWhiteSpace(input)) return "";
            string value = input.Replace('\r', ' ').Replace('\n', ' ');
            return value.Length <= 48 ? value : value.Substring(0, 47) + "…";
        }
        static void Report(string state, RouteMonitor monitor) {
            string message;
            switch (state) {
                case "Idle": message = "等待雷神的加速成功记录和心跳。"; break;
                case "NoTunnel": message = "开启代理的 TUN 模式后会自动检测。自定义网卡可在高级设置里指定。"; break;
                case "ManyTunnels": message = "发现多个 TUN 默认出口，请仅保留正在使用的代理。"; break;
                case "NoClient": message = "打开加速器并开始加速。未识别的客户端可在高级设置里添加。"; break;
                case "Multiple": message = "多款加速器同时有流量。只保留一款加速，稍后会自动恢复。"; break;
                case "NoProcess": message = "等待所选加速器程序运行。"; break;
                case "Learning": message = "正在等待稳定的节点流量。可以先进入游戏大厅。"; break;
                case "Overflow": message = "匹配的目标过多，已暂停分流。请缩小进程或端口范围。"; break;
                case "Unavailable": message = "Windows 网络事件暂不可用。请稍后重试或改用固定节点。"; break;
                case "Waiting": message = "等待 TUN 和可用的物理网络"; break;
                case "Active": case "Direct": case "Partial": message = monitor.Summary; break;
                case "Conflict": message = "请核对 TUN 网卡和其他路由规则。现有设置已保留。"; break;
                default: state = "Error"; message = "暂时无法验证分流，将自动重试"; break;
            }
            string text = state + "\n" + message + "\n" + StatusLabel(monitor.Client) + "\n"
                + StatusLabel(monitor.Network) + "\n";
            if (text == previous && (DateTime.UtcNow - written).TotalSeconds < 25) return;
            try {
                File.WriteAllText(Setup.Status, text, new UTF8Encoding(false));
                written = DateTime.UtcNow;
                previous = text;
            } catch (IOException) {}
        }

        static int Watch() {
            try {
                using (Setup.Acquire()) {
                    var profile = Setup.Load();
                    NetworkEvents.Recover();
                    using (var monitor = new RouteMonitor(profile)) {
                        while (!File.Exists(Setup.StopFile)) {
                            try {
                                Report(monitor.Poll(), monitor);
                            } catch (Exception) {
                                // A short file lock must not tear down a working connection.
                                // The finite lifetime of new routes bounds prolonged failures.
                                Report("Error", monitor);
                            }
                            Thread.Sleep(4000);
                        }
                        return 0;
                    }
                }
            } catch { return 1; }
        }
    }
}
