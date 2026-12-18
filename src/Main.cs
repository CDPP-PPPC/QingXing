using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace QingXing {
    static class Program {
        public const string Version = "0.1.0";
        static bool Admin() {
            return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        }
        [STAThread] static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool preview = args.Length == 1 && args[0] == "--preview";
            try {
                if (preview) {
                    using (var form = new Dashboard(true)) {
                        form.Show(); form.ReadPreview(); form.PerformLayout(); form.Refresh();
                        using (var bitmap = new Bitmap(form.Width, form.Height)) {
                            form.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                            bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "preview.png"));
                        }
                    }
                    return;
                }
                if (!Admin()) {
                    Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory });
                    return;
                }
                bool own, legacyFree;
                using (var mutex = new Mutex(true, @"Local\QingXing_Public", out own))
                using (var legacyMutex = new Mutex(true, @"Local\QingXing_83DF_v1", out legacyFree)) {
                    if (!own || !legacyFree) { MessageBox.Show("轻行或旧版轻行已经在运行，请先恢复并退出已有窗口。"); return; }
                    Application.Run(new Dashboard(false));
                }
            } catch (Exception e) {
                if (preview) { Console.Error.WriteLine(e.ToString()); Environment.ExitCode = 1; }
                else MessageBox.Show(e.GetBaseException().Message, "轻行 · 无法启动");
            }
        }
    }

    sealed class Dashboard : Form {
        readonly Color ink = Color.FromArgb(21, 48, 49), accent = Color.FromArgb(11, 106, 85), muted = Color.FromArgb(78, 92, 97);
        readonly Device device;
        readonly Session session;
        readonly bool preview;
        readonly Timer timer = new Timer { Interval = 15000 };
        readonly DischargeSession discharge = new DischargeSession();
        readonly Button[] levels = new Button[7];
        Label powerLabel, detailsLabel, gpuLabel, screenLabel, planLabel, goalLabel;
        TextBox events;
        CheckBox auto, refresh, fan, wallpaper;
        NumericUpDown cpu, goal;
        Button enable, restore, diagnose, manual;
        int stage = 3;
        uint? customCap;
        bool busy, closing, lastActive;
        DateTime lastStageChange, lastRecord, lastHardware;

        public Dashboard(bool previewMode) {
            preview = previewMode;
            device = Device.Read();
            Text = "轻行续航 QingXing";
            Font = new Font("Microsoft YaHei UI", 10);
            AutoScaleMode = AutoScaleMode.None;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(720, 610);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = preview ? FormStartPosition.Manual : FormStartPosition.CenterScreen;
            if (preview) { Location = new Point(-8000, -8000); ShowInTaskbar = false; }
            BackColor = Color.FromArgb(242, 247, 245);
            ForeColor = ink;

            Caption(22, 13, 676, 25, "轻行续航 · QingXing  " + Program.Version, 12, true, accent);
            Caption(22, 44, 676, 24, device.Manufacturer + " " + device.Model + (device.VerifiedCpuProfile ? " · 已验证的 Legion CPU 档位" : " · Windows 通用档位"), 10, false, muted);
            powerLabel = Caption(22, 77, 676, 48, "正在读取功耗", 25, true, ink);
            detailsLabel = Caption(22, 125, 676, 30, "正在读取电池容量", 11, false, muted);
            planLabel = Caption(22, 163, 676, 25, "电源策略 · 未启动", 10, true, accent);
            gpuLabel = Caption(22, 190, 676, 25, "主屏显卡 · 未读取", 10, false, ink);
            screenLabel = Caption(22, 216, 676, 25, "内屏实际信号 · 未读取", 10, false, ink);
            goalLabel = Caption(22, 244, 676, 30, "续航 · 等待放电数据", 10, false, muted);

            Caption(22, 282, 676, 23, "CPU 档位（插电与电池）", 11, true, ink);
            for (int i = 0; i < levels.Length; i++) {
                int selected = i;
                levels[i] = Button(22 + i * 97, 310, 88, 37, i + " 档 · " + Profiles.Cap(i, device.VerifiedCpuProfile) + "%", delegate { SelectStage(selected); });
                levels[i].Font = new Font(Font.FontFamily, 9);
            }
            Caption(22, 357, 76, 28, "手动上限", 10, false, ink);
            cpu = new NumericUpDown { Location = new Point(101, 358), Size = new Size(63, 28), Minimum = 5, Maximum = 100, Value = Profiles.Cap(3, device.VerifiedCpuProfile) };
            Controls.Add(cpu);
            manual = Button(171, 354, 83, 34, "应用 %", delegate { customCap = (uint)cpu.Value; auto.Checked = false; ApplySelection(true); });
            auto = Check(275, 354, 125, "自动升档", false);
            Caption(415, 357, 95, 28, "目标续航", 10, false, ink);
            goal = new NumericUpDown { Location = new Point(510, 358), Size = new Size(58, 28), Minimum = 4, Maximum = 6, Value = 4 };
            Controls.Add(goal);
            Caption(575, 357, 80, 28, "小时", 10, false, ink);
            refresh = Check(22, 394, 162, "单内屏 60 Hz", true);
            fan = Check(193, 394, 202, "联想安静模式（已验证机型）", device.VerifiedLegion);
            fan.Enabled = device.VerifiedLegion;
            wallpaper = Check(423, 394, 270, "退出 Wallpaper Engine", device.VerifiedLegion);

            events = new TextBox { Location = new Point(22, 430), Size = new Size(676, 94), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = ink, TabStop = false };
            Controls.Add(events);
            enable = Button(22, 536, 136, 40, "启用 / 重新应用", delegate { ApplySelection(true); });
            diagnose = Button(168, 536, 120, 40, "进程诊断", Diagnose);
            Button(298, 536, 124, 40, "GPU / 电源设置", OpenSettings);
            Button(432, 536, 105, 40, "数据目录", OpenData);
            restore = Button(547, 536, 151, 40, "恢复原设置", Restore);
            Caption(22, 581, 676, 23, "亮度由你调节 · 自动档仅在电池供电并取得稳定读数时升档", 9, false, muted);

            session = new Session(device, Log);
            if (session.State.Pending) {
                stage = Math.Max(0, Math.Min(6, session.State.Stage));
                customCap = session.State.CustomCap >= 5 && session.State.CustomCap <= 100 ? (uint?)session.State.CustomCap : null;
                cpu.Value = customCap ?? Profiles.Cap(stage, device.VerifiedCpuProfile);
                Append("检测到已有恢复记录。可继续使用或恢复原设置。");
            }
            if (preview) Append("界面预览 · 仅显示当前读数");
            else Append("请选择档位，再启用电源策略。动态壁纸退出为可选操作。");
            timer.Tick += delegate { Safe(Sample); };
            Shown += delegate { Safe(Sample); if (!preview) timer.Start(); };
            FormClosing += OnDashboardClosing;
            PaintStages();
            // Coordinates are authored in 96-DPI units. Scale the controls and their available space together.
            using (var graphics = CreateGraphics()) {
                float factor = graphics.DpiX / 96f;
                if (factor > 1.01f) Scale(new SizeF(factor, factor));
            }
            var workArea = Screen.PrimaryScreen.WorkingArea;
            if (ClientSize.Width > workArea.Width - 30 || ClientSize.Height > workArea.Height - 45) {
                AutoScroll = true;
                ClientSize = new Size(Math.Min(ClientSize.Width, workArea.Width - 30), Math.Min(ClientSize.Height, workArea.Height - 45));
            }
        }

        Label Caption(int x, int y, int width, int height, string text, float size, bool bold, Color color) {
            var label = new Label { Location = new Point(x, y), Size = new Size(width, height), Text = text, ForeColor = color, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font.FontFamily, size, bold ? FontStyle.Bold : FontStyle.Regular) };
            Controls.Add(label); return label;
        }
        Button Button(int x, int y, int width, int height, string text, Action click) {
            var button = new Button { Location = new Point(x, y), Size = new Size(width, height), Text = text, BackColor = Color.White, ForeColor = ink, FlatStyle = FlatStyle.Flat, TabStop = true };
            button.FlatAppearance.BorderSize = 0;
            button.Click += delegate { Safe(click); };
            Controls.Add(button); return button;
        }
        CheckBox Check(int x, int y, int width, string text, bool value) {
            var box = new CheckBox { Location = new Point(x, y), Size = new Size(width, 28), Text = text, Checked = value, Font = new Font(Font.FontFamily, 9) };
            Controls.Add(box); return box;
        }
        void PaintStages() {
            for (int i = 0; i < levels.Length; i++) {
                bool selected = i == stage && customCap == null;
                levels[i].BackColor = selected ? accent : Color.White;
                levels[i].ForeColor = selected ? Color.White : ink;
            }
            enable.BackColor = accent; enable.ForeColor = Color.White;
        }
        void Safe(Action task) {
            if (busy) return;
            try { busy = true; task(); }
            catch (Exception e) { Log("未完成 · " + e.GetBaseException().Message); }
            finally { busy = false; PaintStages(); }
        }
        void Append(string message) {
            if (events.TextLength > 26000) events.Clear();
            events.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);
        }
        void Log(string message) { Append(message); if (!preview) try { Session.Record(message); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        void SelectStage(int selected) {
            stage = selected; customCap = null; auto.Checked = false;
            cpu.Value = Profiles.Cap(stage, device.VerifiedCpuProfile);
            if (session.Current) ApplySelection(false); else { Log("已选择 " + stage + " 档，点击启用后应用"); }
        }
        void ApplySelection(bool extras) {
            if (preview) return;
            session.Apply(stage, customCap);
            if (extras) session.Extras(refresh.Checked, fan.Checked, wallpaper.Checked);
            discharge.Clear(); lastStageChange = DateTime.UtcNow; lastHardware = DateTime.MinValue;
            Sample();
        }

        void Sample() {
            DateTime now = DateTime.UtcNow;
            var reading = Battery.Read();
            bool active = session.Current;
            if (active != lastActive) { discharge.Clear(); lastStageChange = now; lastActive = active; }
            if (reading.Present && reading.Percent >= 0) {
                detailsLabel.Text = reading.Valid ? string.Format("电池 {0}%  ·  {1:F1}/{2:F1} Wh", reading.Percent, reading.RemainingWh, reading.FullWh) : "电池 " + reading.Percent + "% · 容量不可可靠读取";
            } else detailsLabel.Text = "当前未取得电池数据";

            if (discharge.Add(reading, now)) {
                powerLabel.Text = string.Format("{0:F1} W   /   均值 {1:F1} W", reading.Watts, discharge.Average);
                double estimate = reading.FullWh * .9 / (discharge.CapacityAverage > 0 ? discharge.CapacityAverage : discharge.Average);
                goalLabel.Text = string.Format("{0} 小时目标 ≤ {1:F1} W  ·  满充至 10% 估算 {2:F2} 小时{3}", (int)goal.Value, reading.Budget((int)goal.Value), estimate, discharge.CapacityAverage > 0 ? "（容量差）" : "（短期功耗）");
                if (!preview && (now - lastRecord).TotalSeconds >= 60) {
                    Session.RecordBattery(discharge.Csv(reading, stage, active, device.VerifiedCpuProfile)); lastRecord = now;
                }
            } else {
                powerLabel.Text = reading.OnBattery ? "等待有效放电数据" : "交流供电";
                goalLabel.Text = reading.Valid ? string.Format("{0} 小时目标 ≤ {1:F1} W  ·  保留 10% 电量", (int)goal.Value, reading.Budget((int)goal.Value)) : "取得可靠的容量读数后显示续航估算";
            }

            planLabel.Text = active ? "电源策略 · " + (session.State.CustomCap > 0 ? "手动 " + session.State.CustomCap + "%" : session.State.Stage + " 档") + "已启用" : session.State.Pending ? "电源策略 · 有待恢复设置" : "电源策略 · 未启用";
            if ((now - lastHardware).TotalSeconds >= 60) {
                lastHardware = now;
                gpuLabel.Text = "主屏显卡 · " + Display.Output();
                if (device.VerifiedLegion) try { gpuLabel.Text += " · " + Legion.GraphicsStatus(device); } catch (Exception) { gpuLabel.Text += " · 联想模式未验证"; }
                try { screenLabel.Text = "内屏实际信号 · " + Display.InternalPanel(); } catch (Exception e) { screenLabel.Text = "内屏实际信号 · " + e.Message; }
            }
            // Automatic decisions require fresh samples for the present configuration.
            if (!preview && active && customCap == null && discharge.ShouldIncrease(stage, auto.Checked, reading, (int)goal.Value, lastStageChange, now)) {
                int next = stage + 1;
                lastStageChange = now;
                session.Apply(next, null);
                stage = next; cpu.Value = Profiles.Cap(stage, device.VerifiedCpuProfile);
                discharge.Clear();
                PaintStages();
            }
            restore.Enabled = session.State.Pending;
        }

        async void Diagnose() {
            diagnose.Enabled = false;
            Append("正在测量 5 秒进程活动……");
            try {
                string[] results = await Task.Run(() => AppActivity.Measure());
                if (!IsDisposed) foreach (string line in results) Append(line);
            } catch (Exception e) { if (!IsDisposed) Append("进程诊断不可用 · " + e.Message); }
            finally { if (!IsDisposed) diagnose.Enabled = true; }
        }
        void OpenSettings() {
            const string legionZone = @"Lenovo\LegionZone\LZMain.exe";
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), legionZone);
            string target = device.VerifiedLegion && File.Exists(path) ? path : "ms-settings:powersleep";
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        void OpenData() { Directory.CreateDirectory(Session.Data); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Session.Data + "\"") { UseShellExecute = true }); }
        void Restore() { auto.Checked = false; session.Restore(); discharge.Clear(); lastHardware = DateTime.MinValue; Sample(); }
        public void ReadPreview() { if (preview) Safe(Sample); }
        void OnDashboardClosing(object sender, FormClosingEventArgs e) {
            if (preview || closing || e.CloseReason == CloseReason.WindowsShutDown) return;
            closing = true;
            try {
                if (session.State.Pending && !session.Restore() && MessageBox.Show("部分设置待恢复。仍要关闭窗口吗？", "轻行", MessageBoxButtons.YesNo) != DialogResult.Yes) e.Cancel = true;
            } catch (Exception error) { MessageBox.Show(error.Message, "恢复未完成"); e.Cancel = true; }
            finally { closing = false; if (!e.Cancel) timer.Stop(); }
        }
    }
}
