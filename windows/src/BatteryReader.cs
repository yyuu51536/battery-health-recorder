using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Xml;

namespace BatteryHealthRecorder
{
    internal sealed class BatteryData
    {
        public string Name = "", Manufacturer = "", SerialNumber = "", Chemistry = "";
        public double? DesignCapacity, FullChargeCapacity, CycleCount, RemainingCapacity, Voltage;
        public bool? PowerOnline, Charging;
    }

    /// <summary>
    /// 取得元 (上から優先、足りない値は下で補完):
    ///   1. WMI root\wmi (BatteryStaticData / BatteryFullChargedCapacity / BatteryCycleCount / BatteryStatus)
    ///   2. powercfg /batteryreport /xml
    ///   3. Win32_Battery (充電残量のみ)
    /// </summary>
    internal static class BatteryReader
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static List<Dictionary<string, string>> GetRecords()
        {
            string now = DateTime.Now.ToString(Csv.TimeFormat, Inv);
            var wmi = GetWmi();
            var w32 = Query(@"root\cimv2", "Win32_Battery");

            bool needPowercfg = wmi.Count == 0 || wmi.Any(w => w.DesignCapacity == null || w.FullChargeCapacity == null || w.CycleCount == null);
            var pc = needPowercfg ? GetPowercfg() : new List<BatteryData>();

            var records = new List<Dictionary<string, string>>();
            int count = Math.Max(wmi.Count, pc.Count);
            for (int i = 0; i < count; i++)
            {
                BatteryData w = i < wmi.Count ? wmi[i] : null;
                BatteryData p = null;
                // powercfg 側はシリアル番号で突き合わせ、無ければ順番で対応させる
                if (w != null && w.SerialNumber != "")
                    p = pc.FirstOrDefault(x => x.SerialNumber != "" && x.SerialNumber == w.SerialNumber);
                if (p == null && i < pc.Count) p = pc[i];

                var sources = new List<string>();
                double? Num(Func<BatteryData, double?> f)
                {
                    if (w != null && f(w) != null) { Add(sources, "WMI"); return f(w); }
                    if (p != null && f(p) != null) { Add(sources, "powercfg"); return f(p); }
                    return null;
                }
                string Str(Func<BatteryData, string> f)
                {
                    if (w != null && f(w) != "") return f(w);
                    if (p != null && f(p) != "") return f(p);
                    return "";
                }

                double? design = Num(b => b.DesignCapacity);
                double? fcc = Num(b => b.FullChargeCapacity);
                double? cyc = Num(b => b.CycleCount);
                string name = Str(b => b.Name), maker = Str(b => b.Manufacturer);
                string serial = Str(b => b.SerialNumber), chem = Str(b => b.Chemistry);

                double? remaining = w?.RemainingCapacity, voltage = w?.Voltage;
                bool? online = w?.PowerOnline, charging = w?.Charging;

                double? charge = null;
                if (remaining != null && fcc != null)
                {
                    charge = Math.Min(100.0, remaining.Value / fcc.Value * 100.0);
                }
                else if (i < w32.Count)
                {
                    double? est = ToNum(Prop(w32[i], "EstimatedChargeRemaining"));
                    if (est != null) { charge = est; Add(sources, "Win32_Battery"); }
                }

                double? health = null, wear = null;
                if (design != null && fcc != null)
                {
                    health = fcc.Value / design.Value * 100.0;
                    wear = 100.0 - health.Value;
                }

                var idParts = new[] { name, serial }.Where(s => s != "").ToArray();
                string id = idParts.Length > 0 ? string.Join(" / ", idParts) : "Battery" + (i + 1);

                records.Add(new Dictionary<string, string>
                {
                    ["Timestamp"] = now,
                    ["ComputerName"] = Environment.MachineName,
                    ["BatteryId"] = id,
                    ["Manufacturer"] = maker,
                    ["SerialNumber"] = serial,
                    ["Chemistry"] = chem,
                    ["DesignCapacity_mWh"] = Fmt(design, "0"),
                    ["FullChargeCapacity_mWh"] = Fmt(fcc, "0"),
                    ["HealthPercent"] = Fmt(health, "0.0"),
                    ["WearPercent"] = Fmt(wear, "0.0"),
                    ["CycleCount"] = Fmt(cyc, "0"),
                    ["ChargePercent"] = Fmt(charge, "0"),
                    ["RemainingCapacity_mWh"] = Fmt(remaining, "0"),
                    ["Voltage_mV"] = Fmt(voltage, "0"),
                    ["PowerOnline"] = online == null ? "" : (online.Value ? "True" : "False"),
                    ["Charging"] = charging == null ? "" : (charging.Value ? "True" : "False"),
                    ["Source"] = string.Join("+", sources),
                });
            }
            return records;
        }

        private static void Add(List<string> list, string s) { if (!list.Contains(s)) list.Add(s); }

        private static string Fmt(double? v, string format) => v == null ? "" : v.Value.ToString(format, Inv);

        // ---- WMI ----------------------------------------------------------

        private static List<ManagementObject> Query(string ns, string cls)
        {
            var list = new List<ManagementObject>();
            try
            {
                using (var s = new ManagementObjectSearcher(ns, "SELECT * FROM " + cls))
                using (var results = s.Get())
                {
                    foreach (ManagementObject o in results) list.Add(o);
                }
            }
            catch (Exception) { /* 未対応・権限不足などは「取得できない」として扱う */ }
            return list;
        }

        private static object Prop(ManagementBaseObject o, string name)
        {
            try { return o?[name]; } catch { return null; }
        }

        private static double? ToNum(object v)
        {
            if (v == null) return null;
            try { return Convert.ToDouble(v, Inv); } catch { return null; }
        }

        private static string ToStr(object v) => v == null ? "" : new string(v.ToString().Where(c => !char.IsControl(c)).ToArray()).Trim();

        private static bool? ToBool(object v)
        {
            if (v == null) return null;
            try { return Convert.ToBoolean(v, Inv); } catch { return null; }
        }

        // 0 は「取得できなかった」とみなす
        private static double? NonZero(double? v) => v == 0 ? null : v;

        private static List<BatteryData> GetWmi()
        {
            var stat = Query(@"root\wmi", "BatteryStaticData");
            var full = Query(@"root\wmi", "BatteryFullChargedCapacity");
            var cycle = Query(@"root\wmi", "BatteryCycleCount");
            var status = Query(@"root\wmi", "BatteryStatus");

            string Inst(ManagementObject o) => ToStr(Prop(o, "InstanceName"));
            var names = stat.Concat(full).Concat(status).Select(Inst).Where(n => n != "").Distinct().ToList();

            var list = new List<BatteryData>();
            foreach (string n in names)
            {
                var s = stat.FirstOrDefault(o => Inst(o) == n);
                var f = full.FirstOrDefault(o => Inst(o) == n);
                var c = cycle.FirstOrDefault(o => Inst(o) == n);
                var st = status.FirstOrDefault(o => Inst(o) == n);
                list.Add(new BatteryData
                {
                    Name = ToStr(Prop(s, "DeviceName")),
                    Manufacturer = ToStr(Prop(s, "ManufactureName")),
                    SerialNumber = ToStr(Prop(s, "SerialNumber")),
                    DesignCapacity = NonZero(ToNum(Prop(s, "DesignedCapacity"))),
                    FullChargeCapacity = NonZero(ToNum(Prop(f, "FullChargedCapacity"))),
                    CycleCount = NonZero(ToNum(Prop(c, "CycleCount"))),
                    RemainingCapacity = ToNum(Prop(st, "RemainingCapacity")),
                    Voltage = ToNum(Prop(st, "Voltage")),
                    PowerOnline = ToBool(Prop(st, "PowerOnline")),
                    Charging = ToBool(Prop(st, "Charging")),
                });
            }
            return list;
        }

        // ---- powercfg ------------------------------------------------------

        private static List<BatteryData> GetPowercfg()
        {
            var list = new List<BatteryData>();
            string tmp = Path.Combine(Path.GetTempPath(), "bhr-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var psi = new ProcessStartInfo("powercfg.exe", "/batteryreport /xml /output \"" + tmp + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using (var proc = Process.Start(psi))
                {
                    proc.StandardOutput.ReadToEnd();
                    proc.StandardError.ReadToEnd();
                    if (!proc.WaitForExit(60000)) { try { proc.Kill(); } catch { } }
                    else if (proc.ExitCode != 0) Log.Write("powercfg の終了コード: " + proc.ExitCode);
                }
                if (!File.Exists(tmp)) return list;
                list = ParsePowercfgXml(tmp);
            }
            catch (Exception ex)
            {
                Log.Write("powercfg の解析に失敗: " + ex.Message);
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
            return list;
        }

        internal static List<BatteryData> ParsePowercfgXml(string path)
        {
            var list = new List<BatteryData>();
            var doc = new XmlDocument();
            doc.Load(path);
            var nodes = doc.SelectNodes("/*[local-name()='BatteryReport']/*[local-name()='Batteries']/*[local-name()='Battery']");
            if (nodes == null) return list;
            foreach (XmlNode b in nodes)
            {
                string Child(string name)
                {
                    foreach (XmlNode c in b.ChildNodes) if (c.LocalName == name) return ToStr(c.InnerText);
                    return "";
                }
                double? N(string name)
                {
                    string s = Child(name);
                    return double.TryParse(s, NumberStyles.Float, Inv, out double d) ? NonZero(d) : null;
                }
                list.Add(new BatteryData
                {
                    Name = Child("Id"),
                    Manufacturer = Child("Manufacturer"),
                    SerialNumber = Child("SerialNumber"),
                    Chemistry = Child("Chemistry"),
                    DesignCapacity = N("DesignCapacity"),
                    FullChargeCapacity = N("FullChargeCapacity"),
                    CycleCount = N("CycleCount"),
                });
            }
            return list;
        }
    }
}
