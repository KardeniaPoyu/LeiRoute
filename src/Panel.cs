using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows.Forms;
using Box = System.Windows.Forms.Panel;

namespace LeiRoute
{
    internal sealed class Panel : Form
    {
        const string Auto = "自动识别常用 TUN 网卡";
        static readonly Color Ink = Color.FromArgb(22, 43, 58);
        static readonly Color Muted = Color.FromArgb(73, 94, 107);
        static readonly Color Green = Color.FromArgb(0, 104, 89);
        static readonly Color Mint = Color.FromArgb(229, 247, 241);
        static readonly Color Border = Color.FromArgb(207, 218, 224);
        static readonly Color Gray = Color.FromArgb(242, 246, 249);

        readonly Timer timer = new Timer { Interval = 3000 };
        readonly Box viewport = new Box { Dock = DockStyle.Fill, AutoScroll = true };
        readonly Box sheet = new Box(), banner = new Box();
        readonly Box footer = new Box { Dock = DockStyle.Bottom };
        readonly Font normal = new Font("Microsoft YaHei UI", 10f);
        readonly Font strong = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        readonly Font small = new Font("Microsoft YaHei UI", 9f);
        readonly Font headline = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
        readonly Font wordmark = new Font("Segoe UI", 17f, FontStyle.Bold);
        readonly Label name, subtitle, state, detail, source, tunnel, hint, note, portLabel;
        readonly ComboBox adapter = new ComboBox();
        readonly Button[] modes = new Button[3];
        readonly Button install, remove, close, addApp, dropApp;
        readonly ListBox apps = new ListBox { HorizontalScrollbar = true, IntegralHeight = false };
        readonly TextBox ports = new TextBox { MaxLength = 100 };
        readonly TextBox addresses = new TextBox { Multiline = true, MaxLength = 512, ScrollBars = ScrollBars.Vertical };
        readonly float scale;
        bool arranging, busy, ready, damaged;
        string saved;
        Source mode;
        DateTime lastRequest = DateTime.MinValue;

        internal Panel()
        {
            Text = "LeiRoute  ·  游戏加速器分流";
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
            subtitle = Caption(sheet, "游戏加速器分流    /    v" +
                typeof(Panel).Assembly.GetName().Version.ToString(3), small, Muted);
            subtitle.TextAlign = ContentAlignment.MiddleRight;
            state = Caption(banner, "", headline, Green);
            detail = Caption(banner, "", normal, Ink);
            banner.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Brush brush = new SolidBrush(state.ForeColor))
                    e.Graphics.FillRectangle(brush, 0, 0, Px(4), banner.Height);
            };

            tunnel = Caption(sheet, "TUN 网卡", strong, Ink);
            sheet.Controls.Add(adapter);
            adapter.AccessibleName = "TUN 网卡，选择或输入网卡名称";
            adapter.MaxLength = 256;
            adapter.DropDown += delegate { Adapters(); };
            adapter.TextChanged += delegate { RefreshState(); };
            source = Caption(sheet, "节点来源", strong, Ink);
            string[] labels = { "雷神日志", "加速器进程", "固定 IP" };
            for (int i = 0; i < modes.Length; ++i)
            {
                Source option = (Source)i;
                modes[i] = ActionButton(sheet, labels[i], false);
                modes[i].Click += delegate { SelectMode(option); };
            }

            hint = Caption(sheet, "", normal, Muted);
            sheet.Controls.AddRange(new Control[] { apps, addresses, ports });
            apps.AccessibleName = "已选择的加速器程序";
            addresses.AccessibleName = "公网 IPv4 地址";
            ports.AccessibleName = "目标端口，可留空";
            addApp = ActionButton(sheet, "添加程序", false);
            dropApp = ActionButton(sheet, "移除", false);
            addApp.Click += delegate { ChooseApp(); };
            dropApp.Click += delegate
            {
                if (apps.SelectedIndex >= 0) apps.Items.RemoveAt(apps.SelectedIndex);
                RefreshState();
            };
            apps.SelectedIndexChanged += delegate { dropApp.Enabled = apps.SelectedIndex >= 0; };
            portLabel = Caption(sheet, "指定端口", normal, Ink);
            addresses.TextChanged += delegate { RefreshState(); };
            ports.TextChanged += delegate { RefreshState(); };
            note = Caption(sheet, "登录后自动运行。规则按 IP 生效，其他应用访问同一地址也会直连。", small, Muted);

            footer.Height = Px(74);
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Border)) e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            install = ActionButton(footer, "安装并启用", true);
            remove = ActionButton(footer, "卸载", false);
            close = ActionButton(footer, "关闭", false);
            CancelButton = close;
            close.Click += delegate { Close(); };
            install.Click += delegate { Request("install"); };
            remove.Click += delegate
            {
                if (MessageBox.Show(this, "停止分流并移除 LeiRoute 的计划任务和本地设置？",
                    "卸载 LeiRoute", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes) Request("uninstall");
            };

            Size screen = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            MinimumSize = SizeFromClientSize(new Size(Math.Min(Px(510), screen.Width - Px(24)),
                                                      Math.Min(Px(340), screen.Height - Px(56))));
            ClientSize = new Size(Math.Min(Px(624), screen.Width - Px(24)),
                                  Math.Min(Px(558), screen.Height - Px(56)));
            viewport.Resize += delegate { Arrange(); };
            timer.Tick += delegate { RefreshState(); };
            Profile profile;
            try { profile = Setup.Load(); }
            catch { damaged = true; profile = new Profile(); }
            saved = profile.Encode();
            adapter.Text = profile.Adapter == "" ? Auto : profile.Adapter;
            apps.Items.AddRange(profile.Apps);
            ports.Text = String.Join(", ", profile.Ports);
            addresses.Text = String.Join(Environment.NewLine, profile.Addresses.Select(a => a.ToString()));
            ready = true;
            Source initial = profile.Mode;
            if (!Setup.Installed)
            {
                var clients = System.Diagnostics.Process.GetProcessesByName("leigod");
                if (clients.Length == 0) initial = Source.Process;
                foreach (var client in clients) client.Dispose();
            }
            SelectMode(initial);
            timer.Start();
        }

        void Adapters()
        {
            string previous = adapter.Text;
            ready = false;
            try
            {
                adapter.Items.Clear();
                adapter.Items.Add(Auto);
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                    if (Route.IsVirtualAdapter(nic))
                        adapter.Items.Add(nic.Name);
            }
            catch (NetworkInformationException) { }
            finally { adapter.Text = previous; ready = true; }
        }

        void SelectMode(Source next)
        {
            mode = next;
            for (int i = 0; i < modes.Length; ++i)
            {
                Button b = modes[i];
                bool active = i == (int)mode;
                b.BackColor = active ? Mint : Color.White;
                b.ForeColor = active ? Green : Muted;
                b.FlatAppearance.BorderColor = active ? Green : Border;
                b.FlatAppearance.MouseOverBackColor = active ? Mint : Gray;
                b.Font = active ? strong : normal;
            }
            apps.Visible = ports.Visible = addApp.Visible = dropApp.Visible = portLabel.Visible = mode == Source.Process;
            addresses.Visible = mode == Source.Addresses;
            if (mode == Source.LeiGod)
                hint.Text = "保持代理的 TUN 模式开启，在雷神里选择游戏并开始加速。切换游戏、区服或线路时，LeiRoute 会读取新的加速记录，自动更新直连路由。";
            else if (mode == Source.Process)
                hint.Text = "选择负责加速的程序。根据网络事件推断节点，可能误判。端口留空时跟随高端口 UDP，填入后仅跟随指定端口的 TCP 和 UDP。";
            else hint.Text = "填写 1 到 8 个公网 IPv4，用逗号或换行分隔。只要 TUN 接管该地址就会分流，关闭加速器后仍然有效。";
            RefreshState();
        }

        void ChooseApp()
        {
            using (var picker = new OpenFileDialog { Filter = "应用程序 (*.exe)|*.exe",
                Title = "选择负责节点通信的加速器程序", Multiselect = true, RestoreDirectory = true })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                foreach (string file in picker.FileNames)
                {
                    if (apps.Items.Count == Profile.MaxApps) break;
                    if (!apps.Items.Contains(file)) apps.Items.Add(file);
                }
                if (apps.Items.Count > 0) apps.SelectedIndex = apps.Items.Count - 1;
                RefreshState();
            }
        }

        Profile Current()
        {
            string nic = adapter.Text.Trim();
            return new Profile(mode, nic == Auto ? "" : nic, mode == Source.Process ?
                String.Join("\n", apps.Items.Cast<string>()) : addresses.Text, ports.Text);
        }

        void Request(string command)
        {
            if (busy) return;
            Profile profile = null;
            try { if (command == "install") profile = Current(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "请检查设置"); return; }
            busy = true;
            install.Enabled = remove.Enabled = false;
            try
            {
                if (Setup.Request(command, profile))
                {
                    saved = profile != null ? profile.Encode() : "";
                    damaged = false;
                    lastRequest = DateTime.UtcNow;
                }
            }
            finally
            {
                busy = false;
                install.Enabled = remove.Enabled = true;
                RefreshState();
            }
        }

        static string[] ReadStatus()
        {
            try
            {
                var info = new FileInfo(Setup.Status);
                if (!info.Exists || info.Length > 16384 ||
                    (DateTime.UtcNow - info.LastWriteTimeUtc).TotalSeconds > 95) return null;
                using (var input = new FileStream(Setup.Status, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (var text = new StreamReader(input, Encoding.UTF8))
                {
                    string code = text.ReadLine(), message = text.ReadLine();
                    if (String.IsNullOrWhiteSpace(code) || message == null) return null;
                    return new[] { code.Trim(), message.Trim() };
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        void RefreshState()
        {
            if (!ready || busy || IsDisposed) return;
            bool installed = Setup.Installed, legacy = Setup.LegacyInstall;
            string[] snapshot = installed ? ReadStatus() : null;
            bool starting = (DateTime.UtcNow - lastRequest).TotalSeconds < 12;
            bool changed;
            try { changed = saved != Current().Encode(); } catch { changed = true; }
            string code = !installed ? "New" : damaged ? "Damaged" : legacy ? "Legacy" :
                changed ? "Unsaved" : snapshot != null ? snapshot[0] : starting ? "Starting" : "Stopped";
            string message = snapshot == null ? "" : snapshot[1];
            string title;
            switch (code)
            {
                case "New": title = "选择节点来源"; message = "安装需要管理员权限，关闭面板后分流会继续运行。"; break;
                case "Damaged": title = "配置读取失败"; message = "请重新选择设置并修复安装。"; break;
                case "Legacy": title = "可升级至新版"; message = "应用后将替换旧任务。请在结束对局后升级。"; break;
                case "Unsaved": title = "设置尚未应用"; message = "后台仍按原设置运行。请在结束对局后应用更改。"; break;
                case "Starting": title = "正在启动"; message = "正在等待分流任务就绪。"; break;
                case "Active": title = "自动分流已生效"; break;
                case "Partial": title = "部分节点已直连"; break;
                case "Direct": title = "节点已直连"; break;
                case "Idle": case "NoProcess": title = "已就绪"; break;
                case "Learning": title = "正在识别节点"; break;
                case "Waiting": title = "等待连接"; break;
                case "Overflow": title = "节点过多"; break;
                case "Unavailable": title = "无法识别进程流量"; break;
                case "Conflict": title = "路由冲突"; break;
                case "Error": title = "分流异常"; break;
                default: title = "自动分流未运行"; message = "未收到最近的运行状态。可以尝试修复安装。";
                    code = "Stopped"; break;
            }
            bool warning = new[] { "Stopped", "Error", "Conflict", "Overflow", "Unavailable", "Partial", "Damaged" }.Contains(code);
            bool online = code == "Active" || code == "Direct" || code == "Idle" || code == "NoProcess";
            state.ForeColor = warning ? Color.FromArgb(145, 63, 19) : online ? Green : Ink;
            banner.BackColor = warning ? Color.FromArgb(255, 244, 230) : online ? Mint : Gray;
            state.Text = title;
            detail.Text = message;
            install.Text = !installed ? "安装并启用" : legacy ? "升级并应用" :
                changed && !damaged ? "应用设置" : "修复安装";
            remove.Visible = installed;
            addApp.Enabled = apps.Items.Count < Profile.MaxApps;
            dropApp.Enabled = apps.SelectedIndex >= 0;
            Arrange();
        }

        static Label Caption(Control parent, string text, Font font, Color color)
        {
            var label = new Label { Text = text, Font = font, ForeColor = color, UseMnemonic = false };
            parent.Controls.Add(label);
            return label;
        }

        Button ActionButton(Control parent, string text, bool primary)
        {
            var button = new Button { Text = text, Font = primary ? strong : normal, FlatStyle = FlatStyle.Flat,
                ForeColor = primary ? Color.White : Ink, BackColor = primary ? Green : Color.White,
                UseVisualStyleBackColor = false, Cursor = Cursors.Hand };
            button.FlatAppearance.BorderColor = primary ? Green : Border;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 87, 76) : Color.FromArgb(239, 244, 248);
            parent.Controls.Add(button);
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
                close.SetBounds(right - Px(222), Px(19), Px(82), Px(38));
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
            banner.SetBounds(margin, Px(74), content, y + Px(16));
            y = banner.Bottom + Px(22);
            int offset = Px(96), field = content - offset, origin = margin + offset;
            Place(tunnel, margin, y + Px(3), offset);
            adapter.SetBounds(origin, y, field, Px(32));
            y = adapter.Bottom + Px(17);
            Place(source, margin, y + Px(8), offset);
            int gap = Px(7), w = (field - 2 * gap) / 3;
            for (int i = 0; i < 3; ++i)
                modes[i].SetBounds(origin + i * (w + gap), y, i == 2 ? field - 2 * (w + gap) : w, Px(36));
            y = Place(hint, margin, modes[0].Bottom + Px(18), content) + Px(12);
            if (mode == Source.Process)
            {
                apps.SetBounds(margin, y, content - Px(108), Px(70));
                addApp.SetBounds(width - margin - Px(98), y, Px(98), Px(32));
                dropApp.SetBounds(addApp.Left, addApp.Bottom + Px(6), Px(98), Px(32));
                y = apps.Bottom + Px(10);
                Place(portLabel, margin, y + Px(3), offset);
                ports.SetBounds(origin, y, field, Px(32));
                y = ports.Bottom;
            }
            if (mode == Source.Addresses)
            {
                addresses.SetBounds(margin, y, content, Px(94));
                y = addresses.Bottom;
            }
            return Place(note, margin, Math.Max(y + Px(14), Px(423)), content) + Px(15);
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
            if (disposing) { normal.Dispose(); small.Dispose(); strong.Dispose(); headline.Dispose(); wordmark.Dispose(); }
        }
    }
}
