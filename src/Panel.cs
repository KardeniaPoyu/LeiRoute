using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Box = System.Windows.Forms.Panel;

namespace LeiRoute
{
    // The panel only reads the monitor's status. Closing the panel does not stop the task.
    internal sealed class Panel : Form
    {
        static readonly Color Ink = Color.FromArgb(22, 43, 58);
        static readonly Color Muted = Color.FromArgb(73, 94, 107);
        static readonly Color Green = Color.FromArgb(0, 104, 89);
        static readonly Color Border = Color.FromArgb(207, 218, 224);
        static readonly string StatusPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LeiRoute", "status.txt");

        readonly Timer timer = new Timer { Interval = 3000 };
        readonly Box viewport = new Box { Dock = DockStyle.Fill, AutoScroll = true };
        readonly Box sheet = new Box();
        readonly Box banner = new Box();
        readonly Box footer = new Box { Dock = DockStyle.Bottom };
        readonly Font normal = new Font("Microsoft YaHei UI", 10f);
        readonly Font strong = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        readonly Font headline = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold);
        readonly Font wordmark = new Font("Segoe UI", 17f, FontStyle.Bold);
        readonly Label name, subtitle, state, detail;
        readonly Label[] keys = new Label[3], values = new Label[3];
        readonly Button install, remove, close;
        readonly float scale;
        bool arranging, busy, showInstall;
        DateTime lastRequest = DateTime.MinValue;

        internal Panel()
        {
            Text = "LeiRoute  ·  雷神自动分流";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Font = normal;
            scale = normal.GetHeight() / normal.GetHeight(96f);
            BackColor = Color.White;
            Controls.Add(viewport);
            Controls.Add(footer);
            viewport.Controls.Add(sheet);
            sheet.Controls.Add(banner);
            sheet.Paint += PaintMark;
            name = Caption(sheet, "LeiRoute", wordmark, Ink);
            subtitle = Caption(sheet, "VALORANT 自动分流", normal, Muted);
            subtitle.TextAlign = ContentAlignment.MiddleRight;
            state = Caption(banner, "", headline, Green);
            detail = Caption(banner, "", normal, Ink);
            banner.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Brush brush = new SolidBrush(state.ForeColor))
                    e.Graphics.FillRectangle(brush, 0, 0, Px(4), banner.Height);
            };

            AddRow(0, "使用方式", "保持 NekoBox 的 TUN 模式开启。在雷神中选择 VALORANT 区服并开始加速，再启动游戏。");
            AddRow(1, "作用范围", "切换区服或节点后，自动更新雷神节点的直连路由。");
            AddRow(2, "登录自启", "安装或修复需要管理员权限。程序会创建 Windows 计划任务，在当前用户登录后自动运行。");

            footer.Height = Px(76);
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Border)) e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            install = ActionButton("安装并启用", true);
            remove = ActionButton("卸载", false);
            close = ActionButton("关闭", false);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            close.Click += delegate { Close(); };
            install.Click += delegate { Request("install"); };
            remove.Click += delegate
            {
                if (MessageBox.Show(this, "确定卸载 LeiRoute 吗？这将停止自动分流并移除登录计划任务。",
                    "卸载 LeiRoute", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes) Request("uninstall");
            };

            Size screen = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            MinimumSize = SizeFromClientSize(new Size(Math.Min(Px(440), screen.Width - Px(24)),
                                                      Math.Min(Px(300), screen.Height - Px(56))));
            ClientSize = new Size(Math.Min(Px(588), screen.Width - Px(24)),
                                  Math.Min(Px(458), screen.Height - Px(56)));
            viewport.Resize += delegate { Arrange(); };
            timer.Tick += delegate { RefreshState(); };
            RefreshState();
            timer.Start();
        }

        void Request(string command)
        {
            if (busy) return;
            busy = true;
            install.Enabled = remove.Enabled = false;
            try { Setup.Request(command); }
            finally
            {
                lastRequest = DateTime.UtcNow;
                busy = false;
                install.Enabled = remove.Enabled = true;
                RefreshState();
            }
        }

        // Read a complete snapshot, tolerating replacement while the writer is active.
        static string[] ReadStatus()
        {
            try
            {
                var info = new FileInfo(StatusPath);
                if (!info.Exists || info.Length > 16384 ||
                    (DateTime.UtcNow - info.LastWriteTimeUtc).TotalSeconds > 95) return null;
                using (var input = new FileStream(StatusPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (var text = new StreamReader(input, Encoding.UTF8))
                {
                    string code = text.ReadLine(), message = text.ReadLine(), region = text.ReadLine();
                    if (String.IsNullOrWhiteSpace(code) || message == null) return null;
                    return new[] { code.Trim(), message.Trim(), (region ?? "").Trim() };
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        void RefreshState()
        {
            if (busy || IsDisposed) return;
            bool installed = Setup.Installed;
            string[] snapshot = installed ? ReadStatus() : null;
            bool starting = (DateTime.UtcNow - lastRequest).TotalSeconds < 12;
            string code = !installed ? "New" : snapshot != null ? snapshot[0] : starting ? "Starting" : "Stopped";
            string message = snapshot == null ? "" : snapshot[1];
            string region = snapshot == null ? "" : snapshot[2];
            string title;
            switch (code)
            {
                case "New":
                    title = "尚未安装";
                    message = "启用自动分流后，重启电脑或切换区服都无需手动运行脚本。";
                    break;
                case "Starting": title = "正在启动"; message = "正在等待自动分流任务就绪。"; break;
                case "Active": title = "自动分流已生效"; break;
                case "Direct": title = "节点已直连"; break;
                case "Idle": title = "已就绪"; break;
                case "Waiting": title = "等待连接"; break;
                case "Conflict": title = "路由冲突"; break;
                case "Error": title = "分流异常"; break;
                default:
                    title = "自动分流未运行";
                    message = "未收到最近的运行状态。可以尝试修复安装。";
                    code = "Stopped";
                    break;
            }
            if (region.Length > 0 && region != "-") title += "  ·  " + region;
            bool repair = code == "Stopped" || code == "Error";
            bool warning = repair || code == "Conflict";
            bool online = code == "Active" || code == "Direct" || code == "Idle";
            state.ForeColor = warning ? Color.FromArgb(145, 63, 19) : online ? Green : Ink;
            banner.BackColor = warning ? Color.FromArgb(255, 244, 230) :
                online ? Color.FromArgb(229, 247, 241) : Color.FromArgb(239, 244, 248);
            state.Text = title;
            detail.Text = message;
            install.Text = installed ? "修复安装" : "安装并启用";
            showInstall = !installed || repair;
            install.Visible = showInstall;
            remove.Visible = installed;
            Arrange();
        }

        void AddRow(int i, string key, string value)
        {
            keys[i] = Caption(sheet, key, strong, Ink);
            values[i] = Caption(sheet, value, normal, Muted);
        }

        static Label Caption(Control parent, string text, Font font, Color color)
        {
            var label = new Label { Text = text, Font = font, ForeColor = color, UseMnemonic = false };
            parent.Controls.Add(label);
            return label;
        }

        Button ActionButton(string text, bool primary)
        {
            var button = new Button { Text = text, Font = primary ? strong : normal, FlatStyle = FlatStyle.Flat,
                ForeColor = primary ? Color.White : Ink, BackColor = primary ? Green : Color.White,
                UseVisualStyleBackColor = false, Cursor = Cursors.Hand };
            button.FlatAppearance.BorderColor = primary ? Green : Border;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 87, 76) : Color.FromArgb(239, 244, 248);
            footer.Controls.Add(button);
            return button;
        }

        int Px(int logical) { return (int)Math.Round(logical * scale); }

        static int Place(Label label, int left, int top, int width)
        {
            width = Math.Max(1, width);
            Size measure = TextRenderer.MeasureText(label.Text, label.Font, new Size(width, Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            label.SetBounds(left, top, width, Math.Max(measure.Height, label.Font.Height) + 2);
            return label.Bottom;
        }

        void Arrange()
        {
            if (arranging || WindowState == FormWindowState.Minimized || viewport.Width < Px(280)) return;
            arranging = true;
            try
            {
                int width = Math.Min(viewport.Width, Px(780)), margin = Px(28);
                int height = ArrangeSheet(width, margin);
                if (height > viewport.Height)
                {
                    width = Math.Min(viewport.Width - SystemInformation.VerticalScrollBarWidth, Px(780));
                    height = ArrangeSheet(width, margin);
                }
                int x = Math.Max(0, (viewport.Width - Math.Min(viewport.Width, Px(780))) / 2);
                sheet.SetBounds(x, viewport.AutoScrollPosition.Y, width, height);
                int right = footer.Width - x - margin;
                remove.SetBounds(x + margin, Px(19), Px(78), Px(38));
                install.SetBounds(right - Px(128), Px(19), Px(128), Px(38));
                close.SetBounds(right - Px(82) - (showInstall ? Px(140) : 0), Px(19), Px(82), Px(38));
            }
            finally { arranging = false; }
        }

        int ArrangeSheet(int width, int margin)
        {
            int content = width - 2 * margin;
            name.SetBounds(margin + Px(43), Px(18), Px(132), Px(40));
            subtitle.SetBounds(margin + Px(176), Px(18), Math.Max(1, content - Px(176)), Px(40));
            int pad = Px(18);
            int y = Place(state, pad, Px(13), content - 2 * pad);
            y = Place(detail, pad, y + Px(5), content - 2 * pad);
            banner.SetBounds(margin, Px(78), content, y + Px(16));
            y = banner.Bottom + Px(23);
            for (int i = 0; i < values.Length; i++)
            {
                int labelEnd = Place(keys[i], margin, y, Px(84));
                y = Math.Max(labelEnd, Place(values[i], margin + Px(92), y, content - Px(92))) + Px(16);
            }
            return y + Px(5);
        }

        void PaintMark(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(28, 21);
            using (var dark = new SolidBrush(Green))
            using (var line = new Pen(Color.White, 2.4f))
            {
                g.FillEllipse(dark, 0, 0, 34, 34);
                line.LineJoin = LineJoin.Round;
                g.DrawLines(line, new[] { new Point(9, 23), new Point(15, 17), new Point(19, 17), new Point(25, 11) });
                g.FillEllipse(Brushes.White, 6, 20, 6, 6);
                g.FillEllipse(Brushes.White, 22, 8, 6, 6);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
            if (disposing) { normal.Dispose(); strong.Dispose(); headline.Dispose(); wordmark.Dispose(); }
        }
    }
}
