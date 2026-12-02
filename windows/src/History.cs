using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BatteryHealthRecorder
{
    /// <summary>記録データ (PowerShell 版と同じ形式の CSV)</summary>
    internal static class Csv
    {
        public const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

        public static readonly string[] Columns =
        {
            "Timestamp", "ComputerName", "BatteryId", "Manufacturer", "SerialNumber", "Chemistry",
            "DesignCapacity_mWh", "FullChargeCapacity_mWh", "HealthPercent", "WearPercent",
            "CycleCount", "ChargePercent", "RemainingCapacity_mWh", "Voltage_mV",
            "PowerOnline", "Charging", "Source",
        };

        public static List<Dictionary<string, string>> Load(string path)
        {
            var rows = new List<Dictionary<string, string>>();
            if (!File.Exists(path)) return rows;
            string text;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, new UTF8Encoding(false), true))
                text = sr.ReadToEnd();

            var records = Parse(text);
            if (records.Count == 0) return rows;
            var header = records[0];
            foreach (var rec in records.Skip(1))
            {
                if (rec.Count == 1 && rec[0] == "") continue;
                var d = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var c in Columns) d[c] = "";
                for (int i = 0; i < header.Count && i < rec.Count; i++) d[header[i]] = rec[i];
                rows.Add(d);
            }
            return rows;
        }

        public static void Append(string path, IEnumerable<Dictionary<string, string>> records)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var sb = new StringBuilder();
            bool isNew = !File.Exists(path) || new FileInfo(path).Length == 0;
            if (isNew) sb.Append(Line(Columns)).Append("\r\n");
            foreach (var r in records)
                sb.Append(Line(Columns.Select(c => r.TryGetValue(c, out var v) ? v : ""))).Append("\r\n");
            try
            {
                // Excel で文字化けしないよう、新規作成時は BOM 付き UTF-8
                using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                {
                    if (isNew) { var bom = Encoding.UTF8.GetPreamble(); fs.Write(bom, 0, bom.Length); }
                    var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
                    fs.Write(bytes, 0, bytes.Length);
                }
            }
            catch (IOException)
            {
                throw new IOException("CSV に書き込めませんでした。Excel などで開いている場合は閉じてから再実行してください。\n" + path);
            }
        }

        private static string Line(IEnumerable<string> fields) =>
            string.Join(",", fields.Select(f => "\"" + (f ?? "").Replace("\"", "\"\"") + "\""));

        internal static List<List<string>> Parse(string text)
        {
            var result = new List<List<string>>();
            var row = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else field.Append(c);
                }
                else if (c == '"') inQuotes = true;
                else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
                else if (c == '\r') { }
                else if (c == '\n') { row.Add(field.ToString()); field.Clear(); result.Add(row); row = new List<string>(); }
                else field.Append(c);
            }
            if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); result.Add(row); }
            return result;
        }

        public static DateTime? ParseTime(string s)
        {
            if (DateTime.TryParseExact(s, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return t;
            if (DateTime.TryParse(s, out t)) return t;
            return null;
        }

        public static double? ParseNum(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (double?)null;
        }
    }

    internal sealed class TrendPoint
    {
        public DateTime Time;
        public double Health;
    }

    /// <summary>劣化ペース (最小二乗法) と 80% 到達予測</summary>
    internal sealed class Trend
    {
        public int Count;
        public TrendPoint First, Latest;
        public double SpanDays;
        public double? PerYear;
        public DateTime? Estimated80;

        public static Trend From(IEnumerable<Dictionary<string, string>> rows)
        {
            var pts = new List<TrendPoint>();
            foreach (var r in rows)
            {
                var t = Csv.ParseTime(r["Timestamp"]);
                var h = Csv.ParseNum(r["HealthPercent"]);
                if (t != null && h != null) pts.Add(new TrendPoint { Time = t.Value, Health = h.Value });
            }
            pts = pts.OrderBy(p => p.Time).ToList();

            var tr = new Trend { Count = pts.Count };
            if (pts.Count == 0) return tr;
            tr.First = pts[0];
            tr.Latest = pts[pts.Count - 1];
            DateTime t0 = tr.First.Time;
            tr.SpanDays = (tr.Latest.Time - t0).TotalDays;

            // 満充電容量は日々ぶれるので、近似直線で傾向を見る (14 日以上・3 件以上)
            if (pts.Count >= 3 && tr.SpanDays >= 14)
            {
                double n = pts.Count, sx = 0, sy = 0, sxx = 0, sxy = 0;
                foreach (var p in pts)
                {
                    double x = (p.Time - t0).TotalDays;
                    sx += x; sy += p.Health; sxx += x * x; sxy += x * p.Health;
                }
                double den = n * sxx - sx * sx;
                if (den != 0)
                {
                    double slope = (n * sxy - sx * sy) / den;
                    double intercept = (sy - slope * sx) / n;
                    tr.PerYear = slope * 365.0;
                    double fitted = intercept + slope * tr.SpanDays;
                    if (slope < 0 && fitted > 80)
                    {
                        double days = (80 - fitted) / slope;
                        if (days < 365 * 30) tr.Estimated80 = tr.Latest.Time.AddDays(days);
                    }
                }
            }
            return tr;
        }
    }
}
