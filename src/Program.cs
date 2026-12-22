using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("LeiRoute")]
[assembly: AssemblyProduct("LeiRoute")]
[assembly: AssemblyDescription("游戏加速器与 TUN 代理分流工具")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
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
        static void Report(string state, string summary) {
            string message;
            switch (state) {
                case "Idle": message = "等待雷神的加速成功记录和心跳。"; break;
                case "NoProcess": message = "等待所选加速器程序运行。"; break;
                case "Learning": message = "正在等待持续通信，请确认选中了负责加速的程序和端口。"; break;
                case "Overflow": message = "匹配的目标过多，已暂停分流。请缩小进程或端口范围。"; break;
                case "Unavailable": message = "Windows 网络事件暂不可用。请稍后重试或改用固定节点。"; break;
                case "Waiting": message = "等待 TUN 和可用的物理网络"; break;
                case "Active": case "Direct": case "Partial": message = summary; break;
                case "Conflict": message = "请核对 TUN 网卡和其他路由规则。现有设置已保留。"; break;
                default: state = "Error"; message = "暂时无法验证分流，将自动重试"; break;
            }
            string text = state + "\n" + message + "\n";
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
                    using (var routes = new RoutePool(profile.Adapter))
                    using (var activity = new ActivitySource(profile)) {
                        while (!File.Exists(Setup.StopFile)) {
                            try {
                                string idle = "Idle", summary;
                                IPAddress[] targets;
                                if (profile.Mode == Source.Process) targets = activity.Read(out idle);
                                else if (profile.Mode == Source.Addresses) targets = profile.Addresses;
                                else {
                                    Relay relay = Relay.Detect();
                                    targets = relay == null ? new IPAddress[0] : new[] { relay.Address };
                                }
                                string state = routes.Update(targets, out summary);
                                Report(state == "Idle" ? idle : state, summary);
                            } catch (Exception) {
                                // A short file lock must not tear down a working connection.
                                // The finite lifetime of new routes bounds prolonged failures.
                                Report("Error", "");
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
