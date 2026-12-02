using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace BatteryHealthRecorder
{
    /// <summary>グラフ付き HTML レポート (テンプレートは exe に埋め込み)</summary>
    internal static class Report
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Build(List<Dictionary<string, string>> history)
        {
            string template;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("report-template.html"))
            using (var sr = new StreamReader(s, Encoding.UTF8))
                template = sr.ReadToEnd();
            return template.Replace("/*__BATTERY_DATA__*/null", ToJson(history));
        }

        internal static string ToJson(List<Dictionary<string, string>> history)
        {
            var sb = new StringBuilder();
            sb.Append("{\"computer\":").Append(S(Environment.MachineName))
              .Append(",\"generated\":").Append(S(DateTime.Now.ToString(Csv.TimeFormat, Inv)))
              .Append(",\"csv\":").Append(S(Program.CsvPath))
              .Append(",\"batteries\":[");

            bool firstBattery = true;
            foreach (var g in history.GroupBy(r => r["BatteryId"]))
            {
                var rows = g.OrderBy(r => Csv.ParseTime(r["Timestamp"]) ?? DateTime.MinValue).ToList();
                var tr = Trend.From(rows);
                var last = rows[rows.Count - 1];
                if (!firstBattery) sb.Append(',');
                firstBattery = false;
                sb.Append("{\"id\":").Append(S(g.Key))
                  .Append(",\"manufacturer\":").Append(S(last["Manufacturer"]))
                  .Append(",\"serial\":").Append(S(last["SerialNumber"]))
                  .Append(",\"chemistry\":").Append(S(last["Chemistry"]))
                  .Append(",\"perYear\":").Append(N(tr.PerYear))
                  .Append(",\"spanDays\":").Append(N(tr.SpanDays))
                  .Append(",\"estimated80\":").Append(tr.Estimated80 == null ? "null" : S(tr.Estimated80.Value.ToString("yyyy-MM-dd", Inv)))
                  .Append(",\"points\":[");
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"t\":").Append(S(r["Timestamp"]))
                      .Append(",\"h\":").Append(N(Csv.ParseNum(r["HealthPercent"])))
                      .Append(",\"full\":").Append(N(Csv.ParseNum(r["FullChargeCapacity_mWh"])))
                      .Append(",\"design\":").Append(N(Csv.ParseNum(r["DesignCapacity_mWh"])))
                      .Append(",\"cycle\":").Append(N(Csv.ParseNum(r["CycleCount"])))
                      .Append(",\"charge\":").Append(N(Csv.ParseNum(r["ChargePercent"])))
                      .Append(",\"source\":").Append(S(r["Source"]))
                      .Append('}');
                }
                sb.Append("]}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string N(double? v)
        {
            if (v == null || double.IsNaN(v.Value) || double.IsInfinity(v.Value)) return "null";
            return v.Value.ToString("R", Inv);
        }

        private static string S(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    // HTML 内の <script> に埋め込むため < > & もエスケープ
                    case '<': case '>': case '&': case '\u2028': case '\u2029':
                        sb.Append("\\u").Append(((int)c).ToString("x4")); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
