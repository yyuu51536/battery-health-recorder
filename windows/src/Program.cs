using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace BatteryHealthRecorder
{
    internal sealed class Options
    {
        public string Command = "gui";
        public string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BatteryHealthRecorder");
        public bool SkipIfRecordedToday;
        public bool Quiet;
        public bool NoOpen;
        public int Last = 20;
        public string At = "12:00";

        public static readonly string[] Commands = { "gui", "menu", "record", "show", "report", "install", "uninstall", "open", "help" };

        // "-Quiet" / "--quiet" / "-skip-if-recorded-today" などどの書き方でも受け付ける
        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (!a.StartsWith("-"))
                {
                    string c = a.ToLowerInvariant();
                    if (!Commands.Contains(c)) throw new ArgumentException("不明なコマンド: " + a);
                    o.Command = c;
                    continue;
                }
                string key = a.TrimStart('-').Replace("-", "").ToLowerInvariant();
                string Next()
                {
                    if (i + 1 >= args.Length) throw new ArgumentException(a + " には値が必要です");
                    return args[++i];
                }
                switch (key)
                {
                    case "datadir": o.DataDir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(Next())); break;
                    case "skipifrecordedtoday": o.SkipIfRecordedToday = true; break;
                    case "quiet": case "q": o.Quiet = true; break;
                    case "noopen": o.NoOpen = true; break;
                    case "last":
                        if (!int.TryParse(Next(), out o.Last) || o.Last < 1) throw new ArgumentException("-Last には 1 以上の数を指定してください");
                        break;
                    case "at":
                        o.At = Next();
                        if (!DateTime.TryParseExact(o.At, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                            throw new ArgumentException("-At は HH:mm 形式で指定してください (例: 21:00)");
                        break;
                    case "help": case "h": case "?": o.Command = "help"; break;
                    default: throw new ArgumentException("不明なオプション: " + a);
                }
            }
            return o;
        }
    }

    internal static class Program
    {
        public static Options Opt = new Options();

        public static string CsvPath => Path.Combine(Opt.DataDir, "battery_history.csv");
        public static string LogPath => Path.Combine(Opt.DataDir, "recorder.log");
        public static string ReportPath => Path.Combine(Opt.DataDir, "battery_report.html");

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                Opt = Options.Parse(args);
            }
            catch (ArgumentException ex)
            {
                ConsoleHost.Setup(false, false);
                Ui.Error(ex.Message);
                Commands.Help();
                ConsoleHost.PauseIfOwnWindow();
                return 2;
            }

            if (Opt.Command == "gui")
            {
                Gui.MainForm.Run();
                return 0;
            }

            ConsoleHost.Setup(Opt.Quiet, Opt.Command == "menu");
            int code = 0;
            try
            {
                switch (Opt.Command)
                {
                    case "menu": Commands.Menu(); break;
                    case "record": Commands.Record(); break;
                    case "show": Commands.Show(); break;
                    case "report": Commands.Report(); break;
                    case "install": Commands.Install(); break;
                    case "uninstall": Commands.Uninstall(); break;
                    case "open": Commands.Open(); break;
                    case "help": Commands.Help(); break;
                }
            }
            catch (Exception ex)
            {
                Log.Write("エラー: " + ex.Message);
                Ui.Error(ex.Message);
                code = 1;
            }
            if (Opt.Command != "menu") ConsoleHost.PauseIfOwnWindow();
            return code;
        }
    }

    /// <summary>
    /// GUI サブシステムの exe なので、必要なときだけコンソールを用意する。
    /// 自動記録 (-Quiet) ではウィンドウを一切出さない。
    /// </summary>
    internal static class ConsoleHost
    {
        [DllImport("kernel32.dll")] private static extern bool AttachConsole(int processId);
        [DllImport("kernel32.dll")] private static extern bool AllocConsole();
        [DllImport("kernel32.dll")] private static extern bool FreeConsole();

        public static bool Available { get; private set; }
        public static bool OwnWindow { get; private set; }

        public static void Setup(bool quiet, bool interactive)
        {
            if (quiet) return;
            // コマンド プロンプトから実行された場合はその画面に出力する (メニューは入力が競合するので新しい画面)
            if (AttachConsole(-1))
            {
                if (!interactive)
                {
                    Available = true;
                    Console.WriteLine();
                    return;
                }
                FreeConsole();
            }
            if (AllocConsole())
            {
                Available = true;
                OwnWindow = true;
                try { Console.Title = "バッテリー劣化レコーダー"; } catch { }
            }
        }

        public static void PauseIfOwnWindow()
        {
            if (!OwnWindow) return;
            Console.WriteLine();
            Console.Write("Enter キーを押すと閉じます...");
            try { Console.ReadLine(); } catch { }
        }
    }

    internal static class Ui
    {
        public static void Line(string text = "", ConsoleColor? color = null, bool newLine = true)
        {
            if (!ConsoleHost.Available) return;
            var old = Console.ForegroundColor;
            if (color.HasValue) Console.ForegroundColor = color.Value;
            if (newLine) Console.WriteLine(text); else Console.Write(text);
            if (color.HasValue) Console.ForegroundColor = old;
        }

        public static void Error(string text) => Line("エラー: " + text, ConsoleColor.Red);

        // 全角文字を 2 桁として幅をそろえる
        public static int Width(string s)
        {
            int w = 0;
            foreach (char c in s ?? "") w += (c >= 0x1100 && !(c >= 0xFF61 && c <= 0xFF9F)) ? 2 : 1;
            return w;
        }

        public static string PadRight(string s, int width) => (s ?? "") + new string(' ', Math.Max(0, width - Width(s)));
        public static string PadLeft(string s, int width) => new string(' ', Math.Max(0, width - Width(s))) + (s ?? "");
    }

    internal static class Log
    {
        public static void Write(string message)
        {
            try
            {
                Directory.CreateDirectory(Program.Opt.DataDir);
                File.AppendAllText(Program.LogPath,
                    DateTime.Now.ToString(Csv.TimeFormat, CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine,
                    new System.Text.UTF8Encoding(true));
            }
            catch { }
        }
    }
}
