using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace LeiRoute {
    internal static class Setup {
        const string Job = "LeiRoute";
        const string Legacy = "LeiRoute - VALORANT";
        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LeiRoute");
        static readonly string Image = Path.Combine(Dir, "LeiRoute.Agent.exe");
        static readonly string Owner = Path.Combine(Dir, "owner.txt");
        static readonly string Settings = Path.Combine(Dir, "profile.txt");
        static readonly string LockFile = Path.Combine(Dir, "monitor.lock");
        internal static readonly string StopFile = Path.Combine(Dir, "stop.flag");
        internal static readonly string Status = Path.Combine(Dir, "status.txt");
        static readonly string Sid = WindowsIdentity.GetCurrent().User.Value;
        static string Self { get { return Assembly.GetExecutingAssembly().Location; } }
        internal static bool TrustedLocation { get { return String.Equals(Self, Image, StringComparison.OrdinalIgnoreCase); } }
        internal static bool Installed { get { return File.Exists(Image) && File.Exists(Owner); } }
        internal static bool Elevated {
            get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        }

        internal static FileStream Acquire() {
            return new FileStream(LockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1, FileOptions.None);
        }
        internal static bool LegacyInstall {
            get {
                if (!Installed) return false;
                if (!File.Exists(Settings)) return true;
                try {
                    Version running;
                    return Version.TryParse(FileVersionInfo.GetVersionInfo(Image).FileVersion, out running) &&
                        running < Assembly.GetExecutingAssembly().GetName().Version;
                } catch (IOException) { return false; }
            }
        }
        internal static Profile Load() {
            if (!File.Exists(Settings)) return new Profile();
            if (new FileInfo(Settings).Length > 8192) throw new IOException("配置文件过大。");
            return Profile.Decode(File.ReadAllText(Settings));
        }
        internal static bool Request(string op, Profile profile) {
            if (op != "install" && op != "uninstall") throw new ArgumentException("未知操作");
            if (TrustedLocation) {
                MessageBox.Show("请使用原来下载的 LeiRoute.exe 管理安装。", "LeiRoute");
                return false;
            }
            try {
                string options = op == "install" ? " " + profile.Encode() : "";
                var p = new ProcessStartInfo(Self, "--" + op + " " + Sid + options) {
                    UseShellExecute = true, Verb = "runas",
                    WorkingDirectory = Environment.SystemDirectory
                };
                using (Process child = Process.Start(p)) {
                    child.WaitForExit();
                    if (child.ExitCode == 5) MessageBox.Show("请使用当前账户的管理员权限完成设置。", "LeiRoute");
                    return child.ExitCode == 0;
                }
            } catch (Win32Exception ex) {
                if (ex.NativeErrorCode != 1223) MessageBox.Show(ex.Message, "LeiRoute");
                return false;
            }
        }

        // The task executes a fixed binary under Program Files, never a user-supplied command.
        static void CheckLocation() {
            if (!Directory.Exists(Dir)) return;
            if ((File.GetAttributes(Dir) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("安装位置是链接，已停止。");
            foreach (string f in new[] {Owner, Image, StopFile, Status, Settings, LockFile}) {
                if (File.Exists(f) && (File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("检测到文件链接，已停止。");
            }
            if (!File.Exists(Owner) || File.ReadAllText(Owner) != Sid)
                throw new IOException("安装目录已被其他程序或账户占用。");
        }
        static void RemoveFiles() {
            foreach (string f in new[] {Image, Status, StopFile, LockFile, Settings, Owner}) {
                if (File.Exists(f)) File.Delete(f);
            }
            if (Directory.Exists(Dir) && Directory.GetFileSystemEntries(Dir).Length == 0) Directory.Delete(Dir);
        }

        static object FindJob(dynamic root, string name) {
            try { return root.GetTask(name); }
            catch (FileNotFoundException) { return null; }
            catch (COMException ex) {
                if (ex.HResult != unchecked((int)0x80070002)) throw;
                return null;
            }
        }

        internal static void Configure(bool install, Profile profile) {
            CheckLocation();
            if (TrustedLocation) throw new IOException("请使用下载的安装文件。");
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            dynamic root = service.GetFolder("\\");
            dynamic old = FindJob(root, Job);
            dynamic legacy = FindJob(root, Legacy);
            if (old != null && legacy != null) throw new IOException("发现两项计划任务，请先检查任务计划程序。");
            string oldName = legacy != null ? Legacy : Job;
            if (legacy != null) old = legacy;
            object prior = null;
            byte[] backup = install && File.Exists(Image) ? File.ReadAllBytes(Image) : null;
            string previous = install && File.Exists(Settings) ? File.ReadAllText(Settings) : null;
            if (old != null) {
                dynamic actions = old.Definition.Actions;
                if (!File.Exists(Owner) || actions.Count != 1 ||
                    !String.Equals((string)actions[1].Path, Image, StringComparison.OrdinalIgnoreCase)
                    || (string)actions[1].Arguments != "--monitor")
                    throw new IOException("计划任务已有同名条目，已保留原设置。");
                prior = old.Definition;
                File.WriteAllText(StopFile, "stop");
                for (int i = 0; i < 24 && old.State == 4; ++i) Thread.Sleep(220);
                if (old.State == 4) { old.Stop(0); Thread.Sleep(600); }
                root.DeleteTask(oldName, 0);
            }
            NetworkEvents.Recover();
            if (!install) { RemoveFiles(); return; }
            bool created = !Directory.Exists(Dir);
            if (created) Directory.CreateDirectory(Dir);
            bool registered = false;
            try {
                File.WriteAllText(Owner, Sid);
                File.Copy(Self, Image, true);
                File.WriteAllText(Settings, profile.Encode());
                if (File.Exists(StopFile)) File.Delete(StopFile);
                if (File.Exists(Status)) File.Delete(Status);
                dynamic task = service.NewTask(0);
                task.RegistrationInfo.Author = "LeiRoute";
                task.RegistrationInfo.Description = "当前用户登录后，按 LeiRoute 设置为游戏加速节点管理临时 IPv4 主机路由。";
                task.Principal.UserId = Sid;
                task.Principal.LogonType = 3;  // interactive token, no stored password
                task.Principal.RunLevel = 1;   // highest available for this user
                dynamic opt = task.Settings;
                opt.Enabled = true;
                opt.Hidden = false;
                opt.AllowDemandStart = true;
                opt.StartWhenAvailable = true;
                opt.DisallowStartIfOnBatteries = false;
                opt.StopIfGoingOnBatteries = false;
                opt.ExecutionTimeLimit = "PT0S";
                opt.MultipleInstances = 2; // ignore new instances
                opt.RestartInterval = "PT1M";
                opt.RestartCount = 3;
                dynamic logon = task.Triggers.Create(9);
                logon.UserId = Sid;
                logon.Enabled = true;
                dynamic run = task.Actions.Create(0);
                run.Path = Image;
                run.Arguments = "--monitor";
                run.WorkingDirectory = Dir;
                dynamic job = root.RegisterTaskDefinition(Job, task, 2, Sid, null, 3, null);
                registered = true;
                job.Run(null);
            } catch {
                if (registered) {
                    try { root.DeleteTask(Job, 0); } catch {}
                }
                if (created) RemoveFiles();
                else if (backup != null) {
                    File.WriteAllBytes(Image, backup);
                    if (previous == null) File.Delete(Settings);
                    else File.WriteAllText(Settings, previous);
                    File.Delete(StopFile);
                    if (prior != null) {
                        dynamic restore = root.RegisterTaskDefinition(oldName, prior, 2, Sid, null, 3, null);
                        restore.Run(null);
                    }
                }
                throw;
            }
        }
    }
}
