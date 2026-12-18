using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Xml.Serialization;

namespace QingXing {
    static class Tests {
        static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        static void Logic() {
            for (int stage = 0; stage <= 6; stage++) {
                foreach (bool legion in new[] { false, true }) {
                    var settings = Profiles.Build(stage, legion, null);
                    Require(settings.Select(s => s.Id).Distinct().Count() == settings.Count, "duplicate settings");
                    Require(settings.Count(s => s.Required) == 2, "core settings required");
                    Require(settings[0].Value == Profiles.Cap(stage, legion), "incorrect cap");
                    Require(settings.Any(s => s.Name == "禁用处理器空闲" && s.Value == 0), "idle must remain enabled");
                    Require(legion || !settings.Any(s => s.Name.Contains("频率上限")), "generic device has model-specific limits");
                }
            }
            Require(Profiles.Cap(3, true) == 35 && Profiles.Cap(3, false) == 55, "profile defaults");
            Require(new Device { Manufacturer = "LENOVO", Model = "83DF", Processor = "Intel(R) Core(TM) i9-14900HX" }.VerifiedCpuProfile, "verified model");
            Require(!new Device { Manufacturer = "Other", Model = "83DF", Processor = "Intel i9-14900HX" }.VerifiedCpuProfile, "wrong manufacturer");
            Require(!new Device { Manufacturer = "LENOVO", Model = "83DF", Processor = "Intel i7" }.VerifiedCpuProfile, "wrong CPU");
            Require(new Display.Signal { Hertz = 59.94 }.Is60 && !new Display.Signal { Hertz = 240 }.Is60, "actual signal");
            var run = new DischargeSession();
            var start = DateTime.UtcNow;
            var reading = new BatteryReading { Present = true, OnBattery = true, FullWh = 80, RemainingWh = 75, Watts = 20 };
            for (int i = 0; i <= 60; i++) {
                reading.RemainingWh = 75 - i * 20.0 / 240;
                Require(run.Add(reading, start.AddSeconds(i * 15)), "valid sample rejected");
            }
            Require(Math.Abs(run.CapacityAverage - 20) < .001, "capacity calculation");
            Require(run.ShouldIncrease(3, true, reading, 4, start, start.AddMinutes(15)), "auto adjustment");
            Require(!run.ShouldIncrease(6, true, reading, 4, start, start.AddMinutes(15)), "auto exceeded available stages");
            Require(!run.ShouldIncrease(3, false, reading, 4, start, start.AddMinutes(15)), "manual adjusted automatically");
            reading.OnBattery = false; Require(!run.Add(reading, start.AddMinutes(16)) && run.Count == 0, "AC sample mixed with battery");
            reading.OnBattery = true; run.Add(reading, start.AddMinutes(17));
            run.Add(reading, start.AddMinutes(18)); Require(run.Count == 1, "sleep gap not reset");
            var saved = new Recovery { OriginalPlan = Guid.NewGuid(), CopyPlan = Guid.NewGuid(), OriginalHz = 240, OriginalFan = 2 };
            using (var stream = new MemoryStream()) {
                var serializer = new XmlSerializer(typeof(Recovery));
                serializer.Serialize(stream, saved); stream.Position = 0;
                var restored = (Recovery)serializer.Deserialize(stream);
                Require(restored.Pending && restored.CopyPlan == saved.CopyPlan && restored.OriginalHz == 240, "recovery serialization");
            }
        }
        [STAThread] static int Main(string[] args) {
            Console.OutputEncoding = Encoding.UTF8;
            try {
                Logic(); Console.WriteLine("PASS power profile, battery, device compatibility and recovery logic");
                if (args.Contains("--probe")) {
                    var device = Device.Read(); var battery = Battery.Read();
                    Console.WriteLine("Device: " + device.Manufacturer + " " + device.Model + "; " + device.Processor);
                    Console.WriteLine("Verified Legion CPU: " + device.VerifiedCpuProfile);
                    Console.WriteLine(string.Format("Battery: {0}% {1:F2}/{2:F2} Wh, discharge {3:F2} W, AC {4}", battery.Percent, battery.RemainingWh, battery.FullWh, battery.Watts, !battery.OnBattery));
                    Console.WriteLine("Active scheme: " + PowerPlan.Active());
                    Console.WriteLine("Display owner: " + Display.Output());
                    try { Console.WriteLine("Panel: " + Display.InternalPanel()); } catch (Exception e) { Console.WriteLine("Panel unavailable: " + e.Message); }
                }
                if (args.Contains("--test-plan")) {
                    Guid original = PowerPlan.Active(), copy = PowerPlan.Copy(original);
                    try {
                        for (int stage = 0; stage <= 6; stage++) {
                            PowerPlan.Apply(copy, Profiles.Build(stage, Device.Read().VerifiedCpuProfile, null), Console.WriteLine, false);
                            Require(PowerPlan.Active() == original, "test changed active scheme");
                        }
                    } finally { PowerPlan.Remove(copy); }
                    Console.WriteLine("PASS inactive plan creation, AC/DC setting readback and cleanup");
                }
                if (args.Contains("--test-active")) {
                    Guid original = PowerPlan.Active(), copy = PowerPlan.Copy(original);
                    try {
                        PowerPlan.Apply(copy, Profiles.Build(3, Device.Read().VerifiedCpuProfile, null), Console.WriteLine);
                        Require(PowerPlan.Active() == copy, "test plan not activated");
                    } finally {
                        if (PowerPlan.Active() == copy) PowerPlan.Activate(original);
                        PowerPlan.Remove(copy);
                    }
                    Require(PowerPlan.Active() == original, "original not restored");
                    Console.WriteLine("PASS stage 3 activation and original scheme restoration");
                }
                return 0;
            } catch (Exception e) { Console.Error.WriteLine(e.ToString()); return 1; }
        }
    }
}
