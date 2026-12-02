using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace BatteryHealthRecorder
{
    /// <summary>タスク スケジューラへの登録 (schtasks.exe + タスク定義 XML)</summary>
    internal static class Scheduler
    {
        public const string TaskName = "BatteryHealthRecorder";

        public static bool Exists() => Run("/Query /TN \"" + TaskName + "\"", out _) == 0;

        /// <summary>登録済みタスクの毎日の実行時刻 (HH:mm)。未登録なら null。</summary>
        public static string GetTime()
        {
            if (Run("/Query /TN \"" + TaskName + "\" /XML", out string xml) != 0) return null;
            var m = System.Text.RegularExpressions.Regex.Match(xml, @"<StartBoundary>[^<T]*T(\d{2}:\d{2})");
            return m.Success ? m.Groups[1].Value : "";
        }

        /// <returns>ログオン時のトリガーも登録できたら true</returns>
        public static bool Register(string exePath, string arguments, string at)
        {
            string user = WindowsIdentity.GetCurrent().Name;
            if (Create(BuildXml(exePath, arguments, at, user, withLogon: true), out _)) return true;
            // ログオン トリガーは環境によって管理者権限が必要なため、毎日のみで再試行
            if (Create(BuildXml(exePath, arguments, at, user, withLogon: false), out string output)) return false;
            throw new InvalidOperationException("タスクの登録に失敗しました: " + output.Trim());
        }

        public static void Delete()
        {
            if (Run("/Delete /TN \"" + TaskName + "\" /F", out string output) != 0)
                throw new InvalidOperationException("タスクの削除に失敗しました: " + output.Trim());
        }

        private static bool Create(string xml, out string output)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "bhr-task-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(tmp, xml, Encoding.Unicode);
                return Run("/Create /TN \"" + TaskName + "\" /XML \"" + tmp + "\" /F", out output) == 0;
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        internal static string BuildXml(string exePath, string arguments, string at, string user, bool withLogon)
        {
            var time = DateTime.ParseExact(at, "HH:mm", CultureInfo.InvariantCulture);
            string start = DateTime.Today.Add(time.TimeOfDay).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            string E(string s) => SecurityElement.Escape(s);
            string logon = withLogon
                ? "    <LogonTrigger>\n      <Enabled>true</Enabled>\n      <UserId>" + E(user) + "</UserId>\n    </LogonTrigger>\n"
                : "";
            return
"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" +
"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n" +
"  <RegistrationInfo>\n" +
"    <Description>バッテリーの健全性を 1 日 1 回記録します (BatteryHealthRecorder)</Description>\n" +
"  </RegistrationInfo>\n" +
"  <Triggers>\n" +
"    <CalendarTrigger>\n" +
"      <StartBoundary>" + start + "</StartBoundary>\n" +
"      <Enabled>true</Enabled>\n" +
"      <ScheduleByDay>\n        <DaysInterval>1</DaysInterval>\n      </ScheduleByDay>\n" +
"    </CalendarTrigger>\n" +
logon +
"  </Triggers>\n" +
"  <Principals>\n" +
"    <Principal id=\"Author\">\n" +
"      <UserId>" + E(user) + "</UserId>\n" +
"      <LogonType>InteractiveToken</LogonType>\n" +
"      <RunLevel>LeastPrivilege</RunLevel>\n" +
"    </Principal>\n" +
"  </Principals>\n" +
"  <Settings>\n" +
"    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\n" +
"    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\n" +
"    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n" +
"    <StartWhenAvailable>true</StartWhenAvailable>\n" +
"    <Enabled>true</Enabled>\n" +
"    <ExecutionTimeLimit>PT5M</ExecutionTimeLimit>\n" +
"  </Settings>\n" +
"  <Actions Context=\"Author\">\n" +
"    <Exec>\n" +
"      <Command>" + E(exePath) + "</Command>\n" +
"      <Arguments>" + E(arguments) + "</Arguments>\n" +
"      <WorkingDirectory>" + E(Path.GetDirectoryName(exePath)) + "</WorkingDirectory>\n" +
"    </Exec>\n" +
"  </Actions>\n" +
"</Task>\n";
        }

        private static int Run(string args, out string output)
        {
            var psi = new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            try
            {
                var oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                psi.StandardOutputEncoding = oem;
                psi.StandardErrorEncoding = oem;
            }
            catch { }
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                string e = p.StandardError.ReadToEnd();
                p.WaitForExit();
                output = o + e;
                return p.ExitCode;
            }
        }
    }
}
