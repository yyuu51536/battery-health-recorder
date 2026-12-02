using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace BatteryHealthRecorder
{
    internal static class Commands
    {
        private static Options O => Program.Opt;

        // ---- record ---------------------------------------------------------

        public static void Record()
        {
            var history = Csv.Load(Program.CsvPath);
            if (O.SkipIfRecordedToday)
            {
                string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (history.Any(r => r["Timestamp"].StartsWith(today, StringComparison.Ordinal)))
                {
                    Ui.Line("今日はすでに記録済みのためスキップしました。");
                    return;
                }
            }

            Ui.Line("バッテリー情報を取得しています...");
            var records = BatteryReader.GetRecords();
            if (records.Count == 0)
            {
                Log.Write("バッテリーが見つかりませんでした");
                throw new InvalidOperationException("バッテリーが見つかりませんでした (デスクトップ PC、またはドライバーが情報を提供していない可能性があります)。");
            }

            Csv.Append(Program.CsvPath, records);
            LogRecords(records);

            if (!ConsoleHost.Available) return;
            history.AddRange(records);
            foreach (var r in records)
            {
                double? h = Csv.ParseNum(r["HealthPercent"]);
                Ui.Line();
                Ui.Line("■ " + r["BatteryId"], ConsoleColor.Cyan);
                if (r["Manufacturer"] != "") Ui.Line("  メーカー       : " + r["Manufacturer"]);
                if (r["Chemistry"] != "") Ui.Line("  種類           : " + r["Chemistry"]);
                Ui.Line("  設計容量       : " + Or(r["DesignCapacity_mWh"], "不明") + " mWh");
                Ui.Line("  満充電容量     : " + Or(r["FullChargeCapacity_mWh"], "不明") + " mWh");
                Ui.Line("  健全性         : ", null, false);
                if (h != null)
                    Ui.Line($"{r["HealthPercent"]}% (劣化 {r["WearPercent"]}%) [{HealthLabel(h)}]", HealthColor(h));
                else
                    Ui.Line("取得できませんでした", ConsoleColor.Yellow);
                Ui.Line("  サイクル数     : " + Or(r["CycleCount"], "不明"));
                Ui.Line("  充電残量       : " + (r["ChargePercent"] != "" ? r["ChargePercent"] + "%" : "不明"));
                Ui.Line("  取得元         : " + r["Source"], ConsoleColor.DarkGray);
                WriteTrendSummary(history.Where(x => x["BatteryId"] == r["BatteryId"]));
            }
            Ui.Line();
            Ui.Line("記録しました: " + Program.CsvPath, ConsoleColor.Green);
        }

        // ---- show -----------------------------------------------------------

        public static void Show()
        {
            var history = Csv.Load(Program.CsvPath);
            if (history.Count == 0)
            {
                Ui.Line("まだ記録がありません。まず「record」で記録してください。", ConsoleColor.Yellow);
                return;
            }
            string[] heads = { "日時", "健全性%", "満充電mWh", "設計mWh", "サイクル", "残量%" };
            string[] keys = { "Timestamp", "HealthPercent", "FullChargeCapacity_mWh", "DesignCapacity_mWh", "CycleCount", "ChargePercent" };

            foreach (var g in history.GroupBy(r => r["BatteryId"]))
            {
                Ui.Line();
                Ui.Line($"■ {g.Key}  ({g.Count()} 件)", ConsoleColor.Cyan);
                var rows = g.Skip(Math.Max(0, g.Count() - O.Last)).ToList();
                var widths = heads.Select((hd, i) => Math.Max(Ui.Width(hd), rows.Max(r => Ui.Width(r[keys[i]])))).ToArray();

                Ui.Line(string.Join("  ", heads.Select((hd, i) => i == 0 ? Ui.PadRight(hd, widths[i]) : Ui.PadLeft(hd, widths[i]))));
                Ui.Line(string.Join("  ", widths.Select(w => new string('-', w))));
                foreach (var r in rows)
                {
                    for (int i = 0; i < keys.Length; i++)
                    {
                        string v = r[keys[i]];
                        string cell = i == 0 ? Ui.PadRight(v, widths[i]) : Ui.PadLeft(v, widths[i]);
                        ConsoleColor? color = i == 1 ? HealthColor(Csv.ParseNum(v)) : (ConsoleColor?)null;
                        Ui.Line(cell + (i < keys.Length - 1 ? "  " : ""), color, i == keys.Length - 1);
                    }
                }
                Ui.Line();
                WriteTrendSummary(g);
            }
            Ui.Line();
            Ui.Line("データ: " + Program.CsvPath, ConsoleColor.DarkGray);
        }

        // ---- report ---------------------------------------------------------

        public static void Report()
        {
            var history = Csv.Load(Program.CsvPath);
            if (history.Count == 0)
            {
                Ui.Line("まだ記録がありません。まず「record」で記録してください。", ConsoleColor.Yellow);
                return;
            }
            string html = BatteryHealthRecorder.Report.Build(history);
            Directory.CreateDirectory(O.DataDir);
            File.WriteAllText(Program.ReportPath, html, new System.Text.UTF8Encoding(false));
            Ui.Line("レポートを作成しました: " + Program.ReportPath, ConsoleColor.Green);
            if (!O.NoOpen) Process.Start(new ProcessStartInfo(Program.ReportPath) { UseShellExecute = true });
        }

        // ---- install / uninstall -------------------------------------------

        private static string InstalledExePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BatteryHealthRecorder", "BatteryHealthRecorder.exe");

        /// <summary>exe を決まった場所にコピーしてタスクを登録する。ログオン時トリガーも登録できたら true。</summary>
        public static bool DoInstall(string at, out string target, out string warning)
        {
            string current = Process.GetCurrentProcess().MainModule.FileName;
            target = InstalledExePath;
            warning = null;

            // exe を移動・削除しても自動記録が続くよう、決まった場所にコピーしてから登録する
            if (!string.Equals(Path.GetFullPath(current), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(current, target, true);
                }
                catch (Exception ex)
                {
                    warning = "exe のコピーに失敗したため、現在の場所で登録しました: " + ex.Message;
                    target = current;
                }
            }

            string args = "record --quiet --skip-if-recorded-today --data-dir \"" + O.DataDir.TrimEnd('\\') + "\"";
            bool withLogon = Scheduler.Register(target, args, at);
            Log.Write($"自動記録を登録: 毎日 {at}" + (withLogon ? " + ログオン時" : "") + " / " + target);
            return withLogon;
        }

        public static string InstallMessage(bool withLogon, string at) => withLogon
            ? $"自動記録を登録しました: 毎日 {at} とログオン時 (1 日 1 回まで)"
            : $"自動記録を登録しました: 毎日 {at} (PC が起動していなかった場合は次回起動時に実行)";

        public static void Install()
        {
            bool withLogon = DoInstall(O.At, out string target, out string warning);
            if (warning != null) Ui.Line(warning, ConsoleColor.Yellow);
            Ui.Line(InstallMessage(withLogon, O.At), ConsoleColor.Green);
            Ui.Line("タスク名: " + Scheduler.TaskName, ConsoleColor.DarkGray);
            Ui.Line("実行ファイル: " + target, ConsoleColor.DarkGray);
            Ui.Line("データ: " + Program.CsvPath, ConsoleColor.DarkGray);
        }

        /// <summary>タスクを削除する。登録されていなければ false。</summary>
        public static bool DoUninstall()
        {
            if (!Scheduler.Exists()) return false;
            Scheduler.Delete();
            string current = Process.GetCurrentProcess().MainModule.FileName;
            if (File.Exists(InstalledExePath) &&
                !string.Equals(Path.GetFullPath(current), Path.GetFullPath(InstalledExePath), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(InstalledExePath); } catch { }
            }
            Log.Write("自動記録を解除");
            return true;
        }

        public static void Uninstall()
        {
            if (DoUninstall())
                Ui.Line("自動記録を解除しました (記録済みデータは残っています)。", ConsoleColor.Green);
            else
                Ui.Line("自動記録は登録されていません。", ConsoleColor.Yellow);
        }

        // ---- open / help / menu --------------------------------------------

        public static void Open()
        {
            Directory.CreateDirectory(O.DataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + O.DataDir + "\"") { UseShellExecute = true });
        }

        public static void Help()
        {
            Ui.Line("バッテリー劣化レコーダー for Windows");
            Ui.Line();
            Ui.Line("使い方: BatteryHealthRecorder.exe [コマンド] [オプション]");
            Ui.Line();
            Ui.Line("コマンド:");
            Ui.Line("  (なし)      ウィンドウを表示 (GUI)");
            Ui.Line("  menu        コンソールのメニューを表示");
            Ui.Line("  record      バッテリー情報を取得して記録");
            Ui.Line("  show        履歴と劣化ペースを表示");
            Ui.Line("  report      グラフ付き HTML レポートを作成して開く");
            Ui.Line("  install     毎日の自動記録をタスク スケジューラに登録");
            Ui.Line("  uninstall   自動記録を解除");
            Ui.Line("  open        データ フォルダを開く");
            Ui.Line();
            Ui.Line("オプション:");
            Ui.Line("  --data-dir <フォルダ>      記録の保存先 (既定: %LOCALAPPDATA%\\BatteryHealthRecorder)");
            Ui.Line("  --at <HH:mm>               install: 毎日の記録時刻 (既定: 12:00)");
            Ui.Line("  --last <件数>              show: 表示する件数 (既定: 20)");
            Ui.Line("  --skip-if-recorded-today   record: 今日記録済みなら何もしない");
            Ui.Line("  --quiet                    画面を出さずに実行");
            Ui.Line("  --no-open                  report: 作成後にブラウザで開かない");
        }

        public static void Menu()
        {
            while (true)
            {
                bool task = false;
                try { task = Scheduler.Exists(); } catch { }
                int count = 0;
                try { count = Csv.Load(Program.CsvPath).Count; } catch { }

                Ui.Line();
                Ui.Line("==============================================", ConsoleColor.Cyan);
                Ui.Line("  バッテリー劣化レコーダー for Windows", ConsoleColor.Cyan);
                Ui.Line("==============================================", ConsoleColor.Cyan);
                Ui.Line($"  記録件数: {count} 件   自動記録: {(task ? "有効" : "無効")}");
                Ui.Line();
                Ui.Line("  1. 今すぐ取得して記録");
                Ui.Line("  2. 履歴と劣化ペースを表示");
                Ui.Line("  3. グラフ付きレポートを開く (HTML)");
                Ui.Line("  4. 毎日の自動記録を登録");
                Ui.Line("  5. 自動記録を解除");
                Ui.Line("  6. データ フォルダを開く");
                Ui.Line("  0. 終了");
                Ui.Line("番号を入力: ", null, false);
                string choice = Console.ReadLine();
                if (choice == null) return;
                try
                {
                    switch (choice.Trim())
                    {
                        case "1": Record(); break;
                        case "2": Show(); break;
                        case "3": Report(); break;
                        case "4": Install(); break;
                        case "5": Uninstall(); break;
                        case "6": Open(); break;
                        case "0": return;
                        default: Ui.Line("0〜6 の番号を入力してください。", ConsoleColor.Yellow); break;
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("エラー: " + ex.Message);
                    Ui.Error(ex.Message);
                }
            }
        }

        // ---- 共通 -----------------------------------------------------------

        public static void LogRecords(IEnumerable<Dictionary<string, string>> records) =>
            Log.Write("記録: " + string.Join(" | ", records.Select(r =>
                $"{r["BatteryId"]} 健全性={r["HealthPercent"]}% FCC={r["FullChargeCapacity_mWh"]} 設計={r["DesignCapacity_mWh"]} サイクル={r["CycleCount"]}")));

        private static string Or(string v, string def) => string.IsNullOrEmpty(v) ? def : v;

        public static string HealthLabel(double? h) =>
            h == null ? "不明" : h >= 80 ? "良好" : h >= 60 ? "劣化が進行" : "交換推奨";

        public static ConsoleColor HealthColor(double? h) =>
            h == null ? ConsoleColor.Gray : h >= 80 ? ConsoleColor.Green : h >= 60 ? ConsoleColor.Yellow : ConsoleColor.Red;

        private static void WriteTrendSummary(IEnumerable<Dictionary<string, string>> rows)
        {
            var tr = Trend.From(rows);
            if (tr.Count < 2) return;
            double diff = tr.Latest.Health - tr.First.Health;
            Ui.Line(string.Format(CultureInfo.InvariantCulture,
                "  初回記録 {0:yyyy-MM-dd} から {1:0} 日で {2:+0.0;-0.0;0.0} ポイント ({3:0.0}% → {4:0.0}%)",
                tr.First.Time, tr.SpanDays, diff, tr.First.Health, tr.Latest.Health));
            if (tr.PerYear != null)
            {
                Ui.Line(string.Format(CultureInfo.InvariantCulture, "  劣化ペース (近似直線): {0:+0.0;-0.0;0.0} ポイント/年", tr.PerYear.Value));
                if (tr.Estimated80 != null)
                    Ui.Line("  健全性 80% 到達の目安: " + tr.Estimated80.Value.ToString("yyyy年M月", CultureInfo.InvariantCulture));
            }
            else
            {
                Ui.Line("  ※ 劣化ペースは 14 日以上・3 件以上の記録がたまると表示されます", ConsoleColor.DarkGray);
            }
        }
    }
}
