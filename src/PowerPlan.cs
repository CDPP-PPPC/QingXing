using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace QingXing {
    internal sealed class Setting {
        public readonly Guid Group, Id;
        public readonly string Name;
        public readonly uint Value;
        public readonly bool Required;
        public Setting(string group, string id, string name, uint value, bool required = false) {
            Group = new Guid(group); Id = new Guid(id); Name = name; Value = value; Required = required;
        }
    }

    internal static class Profiles {
        const string Cpu = "54533251-82be-4824-96c1-47b60b740d00";
        const string Max = "bc5038f7-23e0-4960-96da-33abaf5935ec";
        const string Min = "893dee8e-2bef-41e0-89c6-b55d0929964c";
        const string Epp = "36687f9e-e3a5-4dbf-b1dc-15eb381c6863";
        static readonly uint[] StandardCaps = { 100, 85, 70, 55, 40, 25, 15 };
        static readonly uint[] LegionCaps = { 60, 50, 42, 35, 25, 18, 12 };
        static readonly uint[] EfficientFrequency = { 0, 0, 0, 1800, 1200, 900, 600 };
        static readonly uint[] PerformanceFrequency = { 0, 0, 0, 2000, 1600, 1200, 800 };
        static readonly uint[] EfficientMaxCores = { 100, 100, 100, 100, 75, 50, 25 };
        static readonly uint[] PerformanceMaxCores = { 100, 100, 100, 50, 50, 25, 12 };

        public static uint Cap(int stage, bool legion) {
            if (stage < 0 || stage > 6) throw new ArgumentOutOfRangeException("stage");
            return (legion ? LegionCaps : StandardCaps)[stage];
        }

        public static List<Setting> Build(int stage, bool legion, uint? customCap) {
            if (stage < 0 || stage > 6) throw new ArgumentOutOfRangeException("stage");
            uint cap = customCap ?? Cap(stage, legion);
            if (cap < 5 || cap > 100) throw new ArgumentOutOfRangeException("customCap");
            var result = new List<Setting>();
            result.Add(new Setting(Cpu, Max, "CPU 最大状态", cap, true));
            result.Add(new Setting(Cpu, Min, "CPU 最小状态", 5, true));
            result.Add(new Setting(Cpu, Epp, "能源性能偏好", legion ? 100u : (uint)Math.Min(100, 65 + stage * 8)));
            result.Add(new Setting(Cpu, "be337238-0d82-4146-a960-4f3749d470c7", "处理器性能提升模式", 0));
            uint minCores = legion && stage >= 4 ? (stage == 4 ? 15u : stage == 5 ? 10u : 5u) : 0u;
            result.Add(new Setting(Cpu, "0cc5b647-c1df-4637-891a-dec35c318583", "最小非停放核心比例", minCores));
            result.Add(new Setting(Cpu, "5d76a2ca-e8c0-402f-a133-2158492d58ad", "禁用处理器空闲", 0));
            result.Add(new Setting(Cpu, "9943e905-9a30-4ec1-9b99-44dd3b76f7a2", "空闲状态上限", 0));
            result.Add(new Setting("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", "无线网卡节能", legion ? 3u : 2u));
            result.Add(new Setting("501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", "PCIe 链路节能", 2));
            // Efficiency classes are Windows-defined. Apply the common state limits where the class settings exist.
            result.Add(new Setting(Cpu, "bc5038f7-23e0-4960-96da-33abaf5935ed", "类别 1 最大状态", cap));
            result.Add(new Setting(Cpu, "893dee8e-2bef-41e0-89c6-b55d0929964d", "类别 1 最小状态", 5));
            result.Add(new Setting(Cpu, "36687f9e-e3a5-4dbf-b1dc-15eb381c6864", "类别 1 能源偏好", legion ? 100u : (uint)Math.Min(100, 65 + stage * 8)));
            result.Add(new Setting(Cpu, "0cc5b647-c1df-4637-891a-dec35c318584", "类别 1 最小非停放比例", 0));
            result.Add(new Setting(Cpu, "bc5038f7-23e0-4960-96da-33abaf5935ee", "类别 2 最大状态", cap));
            result.Add(new Setting(Cpu, "893dee8e-2bef-41e0-89c6-b55d0929964e", "类别 2 最小状态", 5));
            result.Add(new Setting(Cpu, "36687f9e-e3a5-4dbf-b1dc-15eb381c6865", "类别 2 能源偏好", legion ? 100u : (uint)Math.Min(100, 65 + stage * 8)));

            if (legion) {
                result.Add(new Setting(Cpu, "93b8b6dc-0698-4d1c-9ee4-0644e900c85d", "长线程调度", stage == 6 ? 3u : 4u));
                result.Add(new Setting(Cpu, "bae08b81-2d5e-4688-ad6a-13243356654b", "短线程调度", stage >= 5 ? 3u : 4u));
                result.Add(new Setting(Cpu, "ea062031-0e34-4ff1-9b6d-eb1059334028", "能效核最大非停放比例", EfficientMaxCores[stage]));
                result.Add(new Setting(Cpu, "ea062031-0e34-4ff1-9b6d-eb1059334029", "性能核最大非停放比例", PerformanceMaxCores[stage]));
                result.Add(new Setting(Cpu, "75b0ae3f-bce0-45a7-8c89-c9611c25e100", "能效核频率上限", EfficientFrequency[stage]));
                result.Add(new Setting(Cpu, "75b0ae3f-bce0-45a7-8c89-c9611c25e101", "性能核频率上限", PerformanceFrequency[stage]));
            }
            return result;
        }
    }

    internal static class PowerPlan {
        const string Dll = "powrprof.dll";
        static readonly IntPtr Null = IntPtr.Zero;
        [DllImport(Dll)] static extern int PowerGetActiveScheme(IntPtr key, out IntPtr result);
        [DllImport(Dll)] static extern int PowerDuplicateScheme(IntPtr key, ref Guid source, ref IntPtr result);
        [DllImport(Dll)] static extern int PowerSetActiveScheme(IntPtr key, ref Guid scheme);
        [DllImport(Dll)] static extern int PowerDeleteScheme(IntPtr key, ref Guid scheme);
        [DllImport(Dll)] static extern int PowerWriteFriendlyName(IntPtr key, ref Guid scheme, IntPtr group, IntPtr setting, byte[] value, int size);
        [DllImport(Dll)] static extern int PowerReadFriendlyName(IntPtr key, ref Guid scheme, IntPtr group, IntPtr setting, byte[] value, ref int size);
        [DllImport(Dll)] static extern int PowerReadDCValueIndex(IntPtr key, ref Guid scheme, ref Guid group, ref Guid setting, out uint value);
        [DllImport(Dll)] static extern int PowerReadACValueIndex(IntPtr key, ref Guid scheme, ref Guid group, ref Guid setting, out uint value);
        [DllImport(Dll)] static extern int PowerWriteDCValueIndex(IntPtr key, ref Guid scheme, ref Guid group, ref Guid setting, uint value);
        [DllImport(Dll)] static extern int PowerWriteACValueIndex(IntPtr key, ref Guid scheme, ref Guid group, ref Guid setting, uint value);
        [DllImport(Dll)] static extern uint PowerGetUserConfiguredACPowerMode(out Guid mode);
        [DllImport(Dll)] static extern uint PowerGetUserConfiguredDCPowerMode(out Guid mode);
        [DllImport(Dll)] static extern uint PowerSetUserConfiguredACPowerMode(ref Guid mode);
        [DllImport(Dll)] static extern uint PowerSetUserConfiguredDCPowerMode(ref Guid mode);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);

        static void Check(int result, string operation) {
            if (result != 0) throw new Win32Exception(result, operation + " · " + new Win32Exception(result).Message);
        }
        static Guid Take(IntPtr memory) {
            try { return (Guid)Marshal.PtrToStructure(memory, typeof(Guid)); }
            finally { LocalFree(memory); }
        }
        public static Guid Active() { IntPtr pointer; Check(PowerGetActiveScheme(Null, out pointer), "读取活动电源计划"); return Take(pointer); }
        public static readonly Guid EfficiencyMode = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        public static Guid UserMode(bool ac) {
            Guid mode;
            try { Check((int)(ac ? PowerGetUserConfiguredACPowerMode(out mode) : PowerGetUserConfiguredDCPowerMode(out mode)), "读取 Windows 电源模式"); }
            catch (EntryPointNotFoundException) { throw new NotSupportedException("当前 Windows 未提供电源模式接口"); }
            return mode;
        }
        public static void SetUserMode(bool ac, Guid mode) {
            if (UserMode(ac) == mode) return;
            Check((int)(ac ? PowerSetUserConfiguredACPowerMode(ref mode) : PowerSetUserConfiguredDCPowerMode(ref mode)), "设置 Windows 电源模式");
            if (UserMode(ac) != mode) throw new InvalidOperationException("Windows 电源模式回读不一致");
        }
        static string Name(Guid scheme) { return "QingXing " + scheme.ToString("N").Substring(0, 8); }

        public static Guid Copy(Guid source) {
            IntPtr pointer = Null;
            Check(PowerDuplicateScheme(Null, ref source, ref pointer), "复制电源计划");
            Guid copy = Take(pointer);
            if (copy == Guid.Empty || copy == source) throw new InvalidOperationException("副本标识无效");
            try {
                byte[] name = Encoding.Unicode.GetBytes(Name(copy) + "\0");
                Check(PowerWriteFriendlyName(Null, ref copy, Null, Null, name, name.Length), "命名轻行副本");
                return copy;
            } catch { PowerDeleteScheme(Null, ref copy); throw; }
        }

        static bool ExistsAndOwned(Guid scheme) {
            byte[] name = new byte[512]; int size = name.Length;
            int code = PowerReadFriendlyName(Null, ref scheme, Null, Null, name, ref size);
            if (code == 2 || code == 1168) return false;
            Check(code, "读取电源计划名称");
            if (Encoding.Unicode.GetString(name, 0, size).TrimEnd('\0') != Name(scheme))
                throw new InvalidOperationException("电源计划已重命名，拒绝修改其内容");
            return true;
        }

        public static void Activate(Guid scheme) {
            Check(PowerSetActiveScheme(Null, ref scheme), "启用电源计划");
            if (Active() != scheme) throw new InvalidOperationException("活动电源计划未通过回读");
        }

        public static void Remove(Guid scheme) {
            if (scheme == Guid.Empty || !ExistsAndOwned(scheme)) return;
            if (Active() == scheme) throw new InvalidOperationException("当前仍在使用轻行计划");
            Check(PowerDeleteScheme(Null, ref scheme), "删除轻行副本");
        }

        static bool TryRead(Guid plan, Setting setting, bool ac, out uint value) {
            Guid group = setting.Group, id = setting.Id;
            int code = ac ? PowerReadACValueIndex(Null, ref plan, ref group, ref id, out value) : PowerReadDCValueIndex(Null, ref plan, ref group, ref id, out value);
            if (code == 2 || code == 50 || code == 87 || code == 1168) return false;
            Check(code, "读取 " + setting.Name); return true;
        }

        static void Write(Guid plan, Setting setting, bool ac, uint value) {
            Guid group = setting.Group, id = setting.Id;
            int code = ac ? PowerWriteACValueIndex(Null, ref plan, ref group, ref id, value) : PowerWriteDCValueIndex(Null, ref plan, ref group, ref id, value);
            Check(code, "写入 " + setting.Name);
            uint actual;
            if (!TryRead(plan, setting, ac, out actual) || actual != value)
                throw new InvalidOperationException(setting.Name + " 配置回读不一致");
        }

        static void RestoreValue(Guid plan, Setting setting, bool ac, uint expected) {
            uint actual;
            if (!TryRead(plan, setting, ac, out actual) || actual != expected) Write(plan, setting, ac, expected);
        }

        sealed class Previous {
            public Setting Setting;
            public uint Ac, Dc;
        }

        public static int Apply(Guid copy, IList<Setting> settings, Action<string> log, bool activate = true) {
            if (!ExistsAndOwned(copy)) throw new InvalidOperationException("轻行副本已不存在");
            var written = new List<Previous>();
            bool wasActive = Active() == copy;
            try {
                foreach (Setting setting in settings) {
                    uint ac = 0, dc = 0;
                    bool supported;
                    try { supported = TryRead(copy, setting, true, out ac) && TryRead(copy, setting, false, out dc); }
                    catch (Exception e) { if (setting.Required) throw; log("跳过 " + setting.Name + " · " + e.Message); continue; }
                    if (!supported) {
                        if (setting.Required) throw new InvalidOperationException("设备未提供 " + setting.Name);
                        log("跳过未提供的设置 · " + setting.Name); continue;
                    }
                    var old = new Previous { Setting = setting, Ac = ac, Dc = dc };
                    if (ac != setting.Value || dc != setting.Value) {
                        written.Add(old);
                        try {
                            if (ac != setting.Value) Write(copy, setting, true, setting.Value);
                            if (dc != setting.Value) Write(copy, setting, false, setting.Value);
                        } catch (Exception e) {
                            if (setting.Required) throw;
                            // Optional settings are all-or-nothing, on both supply modes.
                            RestoreValue(copy, setting, true, ac); RestoreValue(copy, setting, false, dc);
                            written.RemoveAt(written.Count - 1);
                            log("跳过 " + setting.Name + " · " + e.Message); continue;
                        }
                    }
                }
                if (activate) Activate(copy);
                return written.Count;
            } catch (Exception e) {
                var failures = new List<Exception> { e };
                foreach (Previous previous in written) {
                    try { RestoreValue(copy, previous.Setting, true, previous.Ac); } catch (Exception rollback) { failures.Add(rollback); }
                    try { RestoreValue(copy, previous.Setting, false, previous.Dc); } catch (Exception rollback) { failures.Add(rollback); }
                }
                if (wasActive) try { Activate(copy); } catch (Exception rollback) { failures.Add(rollback); }
                if (failures.Count != 1) throw new AggregateException("配置回滚不完整，请使用恢复功能", failures);
                throw;
            }
        }
    }
}
