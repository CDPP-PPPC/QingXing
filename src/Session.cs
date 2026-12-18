using System;
using System.IO;
using System.Xml.Serialization;

namespace QingXing {
    public sealed class Recovery {
        public Guid OriginalPlan, CopyPlan;
        public int OriginalHz = -1, OriginalFan = -1;
        public bool ModeSaved, WallpaperServiceWasRunning;
        public Guid OriginalAcMode, OriginalDcMode;
        public int Stage = 3;
        public uint CustomCap;
        public bool Pending { get { return CopyPlan != Guid.Empty || OriginalHz > 0 || OriginalFan >= 0 || ModeSaved || WallpaperServiceWasRunning; } }
    }

    internal sealed class Session {
        public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QingXing");
        static readonly string RecoveryFile = Path.Combine(Data, "recovery.xml");
        static readonly XmlSerializer Serializer = new XmlSerializer(typeof(Recovery));
        readonly Action<string> log;
        readonly Device device;
        public Recovery State { get; private set; }
        public bool Current { get { return State.CopyPlan != Guid.Empty && PowerPlan.Active() == State.CopyPlan; } }

        public Session(Device device, Action<string> log) {
            this.device = device; this.log = log;
            State = new Recovery();
            if (File.Exists(RecoveryFile)) using (var input = File.OpenRead(RecoveryFile)) State = (Recovery)Serializer.Deserialize(input);
        }

        void Save() {
            Directory.CreateDirectory(Data);
            string temp = RecoveryFile + ".tmp";
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) {
                Serializer.Serialize(file, State); file.Flush(true);
            }
            if (File.Exists(RecoveryFile)) File.Replace(temp, RecoveryFile, null); else File.Move(temp, RecoveryFile);
        }

        public void Apply(int stage, uint? customCap) {
            bool created = false;
            if (State.CopyPlan == Guid.Empty) {
                State.OriginalPlan = PowerPlan.Active();
                Guid copy = PowerPlan.Copy(State.OriginalPlan);
                State.CopyPlan = copy;
                try { Save(); } catch { PowerPlan.Remove(copy); State.CopyPlan = Guid.Empty; throw; }
                created = true;
            }
            try {
                Guid active = PowerPlan.Active();
                if (active != State.OriginalPlan && active != State.CopyPlan)
                    throw new InvalidOperationException("活动电源计划已被更改，请先恢复轻行，再重新启用");
                int changed = PowerPlan.Apply(State.CopyPlan, Profiles.Build(stage, device.VerifiedCpuProfile, customCap), log);
                State.Stage = stage; State.CustomCap = customCap ?? 0; Save();
                log(string.Format("电源策略已应用 · {0}% CPU 上限 · {1} 项设置发生变化", customCap ?? Profiles.Cap(stage, device.VerifiedCpuProfile), changed));
            } catch {
                if (created) try { RestorePlan(); } catch (Exception error) { log("恢复待完成 · " + error.Message); }
                throw;
            }
        }

        public void Extras(bool refresh, bool quiet, bool wallpaper) {
            Attempt("Windows 最佳能效", delegate {
                Guid ac = PowerPlan.UserMode(true), dc = PowerPlan.UserMode(false);
                if (!State.ModeSaved && (ac != PowerPlan.EfficiencyMode || dc != PowerPlan.EfficiencyMode)) {
                    State.OriginalAcMode = ac; State.OriginalDcMode = dc; State.ModeSaved = true; Save();
                }
                PowerPlan.SetUserMode(true, PowerPlan.EfficiencyMode);
                PowerPlan.SetUserMode(false, PowerPlan.EfficiencyMode);
                log("Windows 最佳能效请求已通过配置回读");
            });
            Attempt("内屏刷新率", delegate {
                if (!refresh) { RestoreDisplay(); return; }
                if (Display.InternalPanel().Is60) { log("内屏实际信号已经是 60 Hz"); return; }
                if (State.OriginalHz < 0) { State.OriginalHz = Display.CurrentModeHz(); Save(); }
                Display.SetHz(60);
                log("内屏实际信号 · " + Display.InternalPanel().ToString());
            });
            Attempt("联想安静模式", delegate {
                if (!quiet) { RestoreFan(); return; }
                int current = Legion.Fan(device);
                if (current == 1) return;
                if (current != 2 && current != 3 && current != 255) throw new InvalidOperationException("未知联想散热状态");
                if (State.OriginalFan < 0) { State.OriginalFan = current; Save(); }
                Legion.SetFan(device, 1); log("联想安静模式已确认");
            });
            if (wallpaper) {
                Attempt("暂停动态壁纸运行服务", delegate {
                    if (!AppActivity.WallpaperServiceRunning()) return;
                    if (!State.WallpaperServiceWasRunning) { State.WallpaperServiceWasRunning = true; Save(); }
                    AppActivity.StopWallpaperService(); log("Wallpaper Engine 服务已暂时停止");
                });
                Attempt("关闭动态壁纸", delegate { AppActivity.CloseWallpapers(log); });
            } else Attempt("恢复动态壁纸运行服务", RestoreWallpaper);
        }

        void Attempt(string name, Action action) { try { action(); } catch (Exception e) { log(name + " · " + e.Message); } }

        void RestorePlan() {
            if (State.CopyPlan == Guid.Empty) return;
            bool restoreOriginal = Current;
            if (restoreOriginal) PowerPlan.Activate(State.OriginalPlan);
            PowerPlan.Remove(State.CopyPlan);
            State.CopyPlan = State.OriginalPlan = Guid.Empty; Save();
            log(restoreOriginal ? "原电源计划已恢复，轻行副本已移除" : "轻行副本已移除，当前电源计划由系统管理");
        }

        void RestoreDisplay() {
            if (State.OriginalHz < 0) return;
            if (Display.InternalPanel().Is60) Display.SetHz(State.OriginalHz);
            State.OriginalHz = -1; Save();
        }

        void RestoreFan() {
            if (State.OriginalFan < 0) return;
            if (Legion.Fan(device) == 1 && State.OriginalFan != 1) {
                if (Battery.Read().OnBattery && (State.OriginalFan == 3 || State.OriginalFan == 255)) throw new InvalidOperationException("插电后再恢复原散热模式");
                Legion.SetFan(device, State.OriginalFan);
            }
            State.OriginalFan = -1; Save();
        }

        void RestorePowerMode() {
            if (!State.ModeSaved) return;
            if (PowerPlan.UserMode(true) == PowerPlan.EfficiencyMode) PowerPlan.SetUserMode(true, State.OriginalAcMode);
            if (PowerPlan.UserMode(false) == PowerPlan.EfficiencyMode) PowerPlan.SetUserMode(false, State.OriginalDcMode);
            State.ModeSaved = false; Save();
        }

        void RestoreWallpaper() {
            if (!State.WallpaperServiceWasRunning) return;
            AppActivity.RestoreWallpaperService();
            State.WallpaperServiceWasRunning = false; Save();
        }

        public bool Restore() {
            Attempt("恢复电源计划", RestorePlan);
            Attempt("恢复 Windows 电源模式", RestorePowerMode);
            Attempt("恢复刷新率", RestoreDisplay);
            Attempt("恢复散热模式", RestoreFan);
            Attempt("恢复动态壁纸运行服务", RestoreWallpaper);
            if (State.Pending) log("尚有待恢复项目，恢复记录已保留");
            return !State.Pending;
        }

        public static void Record(string line) {
            Directory.CreateDirectory(Data);
            File.AppendAllText(Path.Combine(Data, "events.log"), DateTime.Now.ToString("s") + "  " + line + Environment.NewLine);
        }

        public static void RecordBattery(string line) {
            Directory.CreateDirectory(Data);
            string csv = Path.Combine(Data, "battery.csv");
            if (!File.Exists(csv)) File.WriteAllText(csv, "time,remaining_wh,full_wh,watts,recent_watts,stage,plan_active,legion_profile,session_minutes,capacity_average_watts\r\n");
            File.AppendAllText(csv, line + Environment.NewLine);
        }
    }
}
