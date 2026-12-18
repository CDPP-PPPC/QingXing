using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace QingXing {
    internal sealed class BatteryReading {
        public bool OnBattery;
        public bool Present;
        public double FullWh, RemainingWh, Watts;
        public int Percent = -1;
        public bool Valid { get { return Present && FullWh >= 1 && RemainingWh >= 0 && RemainingWh <= FullWh * 1.1; } }
        public bool Discharging { get { return OnBattery && Valid && Watts > 0 && Watts < 400; } }
        public double Budget(int hours) { return FullWh * .9 / hours; }
    }

    internal static class Battery {
        [StructLayout(LayoutKind.Sequential)]
        struct SystemBatteryState {
            public byte AcOnLine, BatteryPresent, Charging, Discharging, Spare1, Spare2, Spare3, Tag;
            public uint MaxCapacity, RemainingCapacity;
            public int Rate;
            public uint EstimatedTime, DefaultAlert1, DefaultAlert2;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct SystemPowerStatus {
            public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public uint BatteryLifeTime, BatteryFullLifeTime;
        }
        [DllImport("powrprof.dll")]
        static extern int CallNtPowerInformation(int level, IntPtr input, uint inputSize, out SystemBatteryState output, uint outputSize);
        [DllImport("kernel32.dll")]
        static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

        public static BatteryReading Read() {
            var reading = new BatteryReading();
            SystemPowerStatus status;
            if (GetSystemPowerStatus(out status)) {
                reading.Present = status.BatteryFlag != 255 && (status.BatteryFlag & 128) == 0;
                reading.OnBattery = status.AcLineStatus == 0;
                if (status.BatteryLifePercent <= 100) reading.Percent = status.BatteryLifePercent;
            }
            SystemBatteryState state;
            if (CallNtPowerInformation(5, IntPtr.Zero, 0, out state, (uint)Marshal.SizeOf(typeof(SystemBatteryState))) != 0)
                return reading;
            reading.Present = state.BatteryPresent != 0;
            reading.OnBattery = state.AcOnLine == 0;
            if (!reading.Present) return reading;
            // Reject unavailable, relative-looking or inconsistent capacity values.
            if (state.MaxCapacity < 1000 || state.MaxCapacity > 500000 || state.RemainingCapacity > state.MaxCapacity * 1.1)
                return reading;
            double ratio = (double)state.RemainingCapacity / state.MaxCapacity * 100;
            if (reading.Percent >= 0 && Math.Abs(reading.Percent - ratio) > 8) return reading;
            reading.FullWh = state.MaxCapacity / 1000.0;
            reading.RemainingWh = state.RemainingCapacity / 1000.0;
            if (reading.Percent < 0) reading.Percent = (int)Math.Round(ratio);
            if (reading.OnBattery && state.Discharging != 0 && state.Rate < 0 && state.Rate > -400000)
                reading.Watts = -state.Rate / 1000.0;
            return reading;
        }
    }

    internal sealed class DischargeSession {
        readonly Queue<double> samples = new Queue<double>();
        DateTime first, last;
        double initialCapacity, fullCapacity;
        public int Count { get { return samples.Count; } }
        public double Average { get { return Count == 0 ? 0 : samples.Average(); } }
        public double Hours { get { return first == default(DateTime) ? 0 : (last - first).TotalHours; } }
        public double UsedWh { get; private set; }
        public double CapacityAverage { get { return Hours >= .25 && UsedWh >= 1 ? UsedWh / Hours : 0; } }

        public void Clear() { samples.Clear(); first = last = default(DateTime); initialCapacity = fullCapacity = UsedWh = 0; }
        public bool Add(BatteryReading reading, DateTime when) {
            if (!reading.Discharging) { Clear(); return false; }
            if (first != default(DateTime) && (when <= last || (when - last).TotalSeconds > 50 ||
                reading.RemainingWh > initialCapacity + .25 || Math.Abs(reading.FullWh - fullCapacity) > 1)) Clear();
            if (first == default(DateTime)) { first = when; initialCapacity = reading.RemainingWh; fullCapacity = reading.FullWh; }
            last = when;
            UsedWh = Math.Max(0, initialCapacity - reading.RemainingWh);
            samples.Enqueue(reading.Watts);
            while (samples.Count > 20) samples.Dequeue();
            return true;
        }

        public bool ShouldIncrease(int stage, bool automatic, BatteryReading reading, int goalHours, DateTime lastChange, DateTime now) {
            return automatic && stage < 6 && reading.Discharging && Count >= 9 &&
                (now - lastChange).TotalMinutes >= 2 && Average > reading.Budget(goalHours) * 1.05;
        }

        public string Csv(BatteryReading reading, int stage, bool active, bool tuned) {
            return string.Format(CultureInfo.InvariantCulture, "{0:s},{1:F3},{2:F3},{3:F2},{4:F2},{5},{6},{7},{8:F2},{9:F2}",
                DateTime.Now, reading.RemainingWh, reading.FullWh, reading.Watts, Average, stage,
                active ? 1 : 0, tuned ? 1 : 0, Hours * 60, CapacityAverage);
        }
    }
}
