using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Windows.Forms;

namespace QingXing {
    internal sealed class Device {
        public string Manufacturer = "未知厂商", Model = "未知型号";
        public string Processor = "未知处理器";
        public bool VerifiedLegion { get { return Manufacturer.IndexOf("Lenovo", StringComparison.OrdinalIgnoreCase) >= 0 && Model == "83DF"; } }
        public bool VerifiedCpuProfile { get { return VerifiedLegion && Processor.IndexOf("i9-14900HX", StringComparison.OrdinalIgnoreCase) >= 0; } }
        public static Device Read() {
            var device = new Device();
            try {
                using (var query = new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem"))
                using (var rows = query.Get()) foreach (ManagementObject row in rows) using (row) {
                    device.Manufacturer = Convert.ToString(row["Manufacturer"]);
                    device.Model = Convert.ToString(row["Model"]); break;
                }
            } catch (ManagementException) { } catch (UnauthorizedAccessException) { }
            try {
                using (var query = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor"))
                using (var rows = query.Get()) foreach (ManagementObject row in rows) using (row) {
                    device.Processor = Convert.ToString(row["Name"]); break;
                }
            } catch (ManagementException) { } catch (UnauthorizedAccessException) { }
            return device;
        }
    }

    internal static class Display {
        // QueryDisplayConfig layout for Windows x64, using active target timing.
        [StructLayout(LayoutKind.Explicit, Size = 72)] struct Path {
            [FieldOffset(32)] public uint TargetModeIndex;
            [FieldOffset(36)] public uint Technology;
        }
        [StructLayout(LayoutKind.Explicit, Size = 64)] struct ModeInfo {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(32)] public uint VerticalNumerator;
            [FieldOffset(36)] public uint VerticalDenominator;
            [FieldOffset(40)] public uint Width;
            [FieldOffset(44)] public uint Height;
        }
        [StructLayout(LayoutKind.Explicit, Size = 220)] struct DevMode {
            [FieldOffset(68)] public ushort Size;
            [FieldOffset(72)] public uint Fields;
            [FieldOffset(84)] public int Orientation;
            [FieldOffset(168)] public int Bits;
            [FieldOffset(172)] public int Width;
            [FieldOffset(176)] public int Height;
            [FieldOffset(184)] public int Hertz;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Adapter {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Label;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] Path[] info, ref uint modes, [Out] ModeInfo[] modeInfo, IntPtr topology);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int index, ref DevMode mode);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint index, ref Adapter adapter, uint flags);

        public sealed class Signal {
            public uint Width, Height;
            public double Hertz;
            public bool Is60 { get { return Math.Abs(Hertz - 60) < .2; } }
            public override string ToString() { return string.Format("{0}×{1} · {2:0.##} Hz", Width, Height, Hertz); }
        }

        public static string Output() {
            for (uint i = 0; ; i++) {
                var adapter = new Adapter { Size = Marshal.SizeOf(typeof(Adapter)) };
                if (!EnumDisplayDevices(null, i, ref adapter, 0)) break;
                if ((adapter.Flags & 5) == 5) return adapter.Label ?? "未知";
            }
            return "未知";
        }

        public static Signal InternalPanel() {
            const uint active = 2;
            for (int attempt = 0; attempt < 3; attempt++) {
                uint paths, modes;
                int result = GetDisplayConfigBufferSizes(active, out paths, out modes);
                if (result != 0) throw new Win32Exception(result);
                var pathInfo = new Path[paths]; var modeInfo = new ModeInfo[modes];
                result = QueryDisplayConfig(active, ref paths, pathInfo, ref modes, modeInfo, IntPtr.Zero);
                if (result == 122) continue;
                if (result != 0) throw new Win32Exception(result);
                if (paths != 1 || Screen.AllScreens.Length != 1) throw new InvalidOperationException("仅在单独使用内屏时调整刷新率");
                var path = pathInfo[0];
                if (path.Technology != 6 && path.Technology != 11 && path.Technology != 13 && path.Technology != 0x80000000)
                    throw new InvalidOperationException("当前为外接显示器");
                if (path.TargetModeIndex >= modes) throw new InvalidOperationException("活动信号不可读");
                var mode = modeInfo[path.TargetModeIndex];
                if (mode.Type != 2 || mode.VerticalNumerator == 0 || mode.VerticalDenominator == 0 || mode.Width == 0 || mode.Height == 0)
                    throw new InvalidOperationException("显示时序不完整");
                return new Signal { Width = mode.Width, Height = mode.Height, Hertz = (double)mode.VerticalNumerator / mode.VerticalDenominator };
            }
            throw new InvalidOperationException("显示布局正在变化");
        }

        public static int CurrentModeHz() {
            InternalPanel();
            var mode = new DevMode { Size = 220 };
            if (!EnumDisplaySettings(Screen.PrimaryScreen.DeviceName, -1, ref mode)) throw new InvalidOperationException("显示模式不可读");
            return mode.Hertz;
        }

        public static void SetHz(int target) {
            var before = InternalPanel();
            if (Math.Abs(before.Hertz - target) < .2) return;
            string device = Screen.PrimaryScreen.DeviceName;
            var current = new DevMode { Size = 220 };
            if (!EnumDisplaySettings(device, -1, ref current)) throw new InvalidOperationException("显示模式不可读");
            for (int i = 0; ; i++) {
                var candidate = new DevMode { Size = 220 };
                if (!EnumDisplaySettings(device, i, ref candidate)) break;
                if (candidate.Width != current.Width || candidate.Height != current.Height || candidate.Orientation != current.Orientation || candidate.Bits != current.Bits || candidate.Hertz != target) continue;
                candidate.Fields = 0x400000; // DM_DISPLAYFREQUENCY only.
                if (ChangeDisplaySettingsEx(device, ref candidate, IntPtr.Zero, 2, IntPtr.Zero) != 0) continue;
                if (ChangeDisplaySettingsEx(device, ref candidate, IntPtr.Zero, 0, IntPtr.Zero) != 0) throw new InvalidOperationException("刷新率切换失败");
                if (Math.Abs(InternalPanel().Hertz - target) >= .2) throw new InvalidOperationException("实际刷新率回读不一致");
                return;
            }
            throw new InvalidOperationException("当前分辨率不支持目标刷新率");
        }
    }

    internal static class Legion {
        static ManagementObject Open(Device device) {
            if (!device.VerifiedLegion) throw new InvalidOperationException("此设备未在联想接口验证名单中");
            using (var query = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM LENOVO_GAMEZONE_DATA"))
            using (var rows = query.Get()) foreach (ManagementObject row in rows) return row;
            throw new InvalidOperationException("未提供联想驱动接口");
        }
        static int Read(ManagementObject device, string name) {
            using (var value = device.InvokeMethod(name, (ManagementBaseObject)null, null)) {
                if (value == null || value["Data"] == null) throw new InvalidOperationException("驱动返回为空");
                return Convert.ToInt32(value["Data"]);
            }
        }
        public static int Fan(Device device) { using (var driver = Open(device)) return Read(driver, "GetSmartFanMode"); }
        public static void SetFan(Device device, int mode) {
            if (mode != 1 && mode != 2 && mode != 3 && mode != 255) throw new ArgumentOutOfRangeException("mode");
            using (var driver = Open(device)) {
                using (var parameters = driver.GetMethodParameters("SetSmartFanMode")) {
                    parameters["Data"] = (uint)mode;
                    using (var response = driver.InvokeMethod("SetSmartFanMode", parameters, null)) { }
                }
                System.Threading.Thread.Sleep(600);
                if (Read(driver, "GetSmartFanMode") != mode) throw new InvalidOperationException("联想模式回读不一致");
            }
        }
        public static string GraphicsStatus(Device device) {
            using (var driver = Open(device)) {
                int mux = Read(driver, "GetGSyncStatus"), integrated = Read(driver, "GetIGPUModeStatus");
                string output = Display.Output();
                if (mux == 1 && output.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) return "独显直连";
                if (mux == 0 && integrated == 1 && output.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0) {
                    using (var query = new ManagementObjectSearcher("SELECT Name, ConfigManagerErrorCode FROM Win32_VideoController"))
                    using (var rows = query.Get()) {
                        var enabled = new List<string>();
                        foreach (ManagementObject row in rows) using (row) {
                            if (Convert.ToInt32(row["ConfigManagerErrorCode"]) == 0) enabled.Add(Convert.ToString(row["Name"]));
                        }
                        if (enabled.Count > 0 && enabled.All(name => name.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0)) return "纯集显已确认";
                    }
                }
                return "独显退出尚未确认";
            }
        }
    }

    internal static class AppActivity {
        static readonly string[] WallpaperApps = { "wallpaper32", "wallpaper64", "webwallpaper64" };
        const string WallpaperService = "Wallpaper Engine Service";
        public static bool WallpaperServiceRunning() {
            var services = ServiceController.GetServices();
            try { return services.Any(service => service.ServiceName == WallpaperService && service.Status == ServiceControllerStatus.Running); }
            finally { foreach (var service in services) service.Dispose(); }
        }
        public static void StopWallpaperService() {
            using (var service = new ServiceController(WallpaperService)) {
                if (service.Status != ServiceControllerStatus.Running) return;
                var dependencies = service.DependentServices;
                try {
                    if (!service.CanStop || dependencies.Any(item => item.Status != ServiceControllerStatus.Stopped))
                        throw new InvalidOperationException("动态壁纸服务有运行中的依赖，无法正常停止");
                } finally { foreach (var dependent in dependencies) dependent.Dispose(); }
                service.Stop(); service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
            }
        }
        public static void RestoreWallpaperService() {
            using (var service = new ServiceController(WallpaperService)) {
                if (service.Status == ServiceControllerStatus.Stopped) service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
            }
        }
        // The explicit wallpaper option may end only these known processes in the current session.
        public static void CloseWallpapers(Action<string> log) {
            int session;
            using (var current = Process.GetCurrentProcess()) session = current.SessionId;
            foreach (string name in WallpaperApps) {
                foreach (var process in Process.GetProcessesByName(name)) using (process) {
                    try {
                        if (process.HasExited || process.SessionId != session) continue;
                        string path = process.MainModule.FileName;
                        if (!string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.OrdinalIgnoreCase) ||
                            path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                        if (process.MainWindowHandle != IntPtr.Zero) process.CloseMainWindow();
                        else process.Kill();
                        log(name + (process.WaitForExit(1200) ? " · 已退出" : " · 仍运行，请从应用菜单退出"));
                    } catch (Exception e) { log(name + " · 退出未确认 · " + e.Message); }
                }
            }
            foreach (string name in WallpaperApps) {
                var running = Process.GetProcessesByName(name);
                try { if (running.Any(process => process.SessionId == session)) log(name + " 仍在运行或已被服务重新启动"); }
                finally { foreach (var process in running) process.Dispose(); }
            }
        }

        sealed class CpuSample { public string Name; public TimeSpan Time; }
        static Dictionary<int, CpuSample> Snapshot() {
            var result = new Dictionary<int, CpuSample>();
            foreach (Process process in Process.GetProcesses()) using (process) {
                try { if (process.Id != 0) result[process.Id] = new CpuSample { Name = process.ProcessName, Time = process.TotalProcessorTime }; }
                catch (Exception) { }
            }
            return result;
        }
        public static string[] Measure() {
            var start = Snapshot();
            var elapsed = Stopwatch.StartNew();
            System.Threading.Thread.Sleep(5000);
            var end = Snapshot();
            double seconds = elapsed.Elapsed.TotalSeconds;
            return end.Where(item => start.ContainsKey(item.Key) && start[item.Key].Name == item.Value.Name)
                .Select(item => new { item.Value.Name, Cpu = (item.Value.Time - start[item.Key].Time).TotalSeconds })
                .Where(item => item.Cpu > 0).GroupBy(item => item.Name)
                .Select(group => new { Name = group.Key, Cpu = group.Sum(item => item.Cpu) })
                .OrderByDescending(item => item.Cpu).Take(8)
                .Select(item => string.Format("{0,-22} {1,5:0.0}% 单逻辑核心", item.Name, item.Cpu / seconds * 100)).ToArray();
        }
    }
}
