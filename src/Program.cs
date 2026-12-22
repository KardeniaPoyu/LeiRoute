using System;
using System.Diagnostics;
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
[assembly: AssemblyDescription("VALORANT 加速节点自动分流")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: ComVisible(false)]
namespace LeiRoute {
    internal static class Program {
        [STAThread]
        static int Main(string[] args) {
            if (args.Length == 1 && args[0] == "--monitor") {
                if (!Setup.TrustedLocation || !Setup.Elevated) return 5;
                return Watch();
            }
            if (args.Length == 2 && (args[0] == "--install" || args[0] == "--uninstall")) {
                try {
                    if (!Setup.Elevated || WindowsIdentity.GetCurrent().User.Value != args[1]) return 5;
                    Setup.Configure(args[0] == "--install");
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
        static void Report(string state, string region) {
            string message;
            switch (state) {
                case "Idle": message = "等待雷神开始加速 VALORANT"; break;
                case "Waiting": message = "等待 TUN 和可用的物理网络"; break;
                case "Active": message = "当前雷神节点已通过物理网卡直连"; break;
                case "Direct": message = "当前节点已有直连路由，无需修改"; break;
                case "Conflict": message = "发现其他路由设置，已保留原配置"; break;
                default: state = "Error"; message = "暂时无法验证分流，将自动重试"; break;
            }
            string text = state + "\n" + message + "\n" + region + "\n";
            if (text == previous && (DateTime.UtcNow - written).TotalSeconds < 25) return;
            try {
                File.WriteAllText(Setup.Status, text, new UTF8Encoding(false));
                written = DateTime.UtcNow;
                previous = text;
            } catch (IOException) {}
        }

        static int Watch() {
            try {
                using (var route = new Route()) {
                    while (!File.Exists(Setup.StopFile)) {
                        try {
                            Relay relay = Relay.Detect();
                            string state = route.Sync(relay == null ? null : relay.Address, false);
                            Report(state, relay == null ? "" : relay.Region);
                        } catch (Exception) {
                            // A short file lock must not tear down a working connection.
                            // The finite lifetime of new routes bounds prolonged failures.
                            Report("Error", "");
                        }
                        Thread.Sleep(4000);
                    }
                    return 0;
                }
            } catch { return 1; }
        }
    }
}
