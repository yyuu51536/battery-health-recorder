using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BatteryHealthRecorder.Gui
{
    internal sealed class MainForm : Form
    {
        public static void Run()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => ShowError(null, e.Exception);
            Application.Run(new MainForm());
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private readonly ComboBox _battery = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Button _record = new Button { Text = "今すぐ記録" };
        private readonly Button _report = new Button { Text = "HTML レポート" };
        private readonly Button _folder = new Button { Text = "データ フォルダ" };
        private readonly TilePanel _tiles = new TilePanel { Dock = DockStyle.Top };
        private readonly HealthChart _chart = new HealthChart { Dock = DockStyle.Fill };
        private readonly DataGridView _grid = new DataGridView { Dock = DockStyle.Fill };
        private readonly CheckBox _auto = new CheckBox { Text = "毎日自動で記録する", AutoSize = true };
        private readonly DateTimePicker _at = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm", ShowUpDown = true };
        private readonly Label _status = new Label { AutoSize = true, ForeColor = Theme.Text2 };
        private readonly Label _autoNote = new Label { AutoSize = true, ForeColor = Theme.Text2 };
        private readonly Timer _atTimer = new Timer { Interval = 900 };

        private readonly Tile _tHealth = new Tile { Caption = "健全性", Hero = true, ShowStatus = true };
        private readonly Tile _tWear = new Tile { Caption = "劣化度", Sub = "100% − 健全性" };
        private readonly Tile _tFull = new Tile { Caption = "満充電容量" };
        private readonly Tile _tCycle = new Tile { Caption = "サイクル数", Sub = "回" };
        private readonly Tile _tPace = new Tile { Caption = "劣化ペース" };
        private readonly Tile _t80 = new Tile { Caption = "80% 到達の目安" };

        private List<Dictionary<string, string>> _history = new List<Dictionary<string, string>>();
        private bool _suppress;

        private int S(int v) => (int)Math.Round(v * Theme.Dpi);

        public MainForm()
        {
            Text = "バッテリー劣化レコーダー";
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
            Font = new Font(Theme.FontName, 9.5f);
            BackColor = Theme.Page;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(S(1000), S(760));
            MinimumSize = new Size(S(640), S(560));

            BuildLayout();

            _record.Click += async (s, e) => await RecordAsync();
            _report.Click += (s, e) =>
            {
                if (_history.Count == 0)
                    MessageBox.Show(this, "まだ記録がありません。先に「今すぐ記録」を押してください。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                else
                    Guard(Commands.Report);
            };
            _folder.Click += (s, e) => Guard(Commands.Open);
            _battery.SelectedIndexChanged += (s, e) => ShowBattery();
            _auto.CheckedChanged += (s, e) => { if (!_suppress) ApplyAuto(); };
            _at.ValueChanged += (s, e) => { if (!_suppress && _auto.Checked) { _atTimer.Stop(); _atTimer.Start(); } };
            _atTimer.Tick += (s, e) => { _atTimer.Stop(); ApplyAuto(); };

            Shown += (s, e) =>
            {
                LoadHistory(null);
                LoadAutoState();
            };
        }

        // ---- レイアウト -------------------------------------------------------

        private void BuildLayout()
        {
            // 上部バー: タイトル + バッテリー選択 | ボタン
            var top = new Panel { Dock = DockStyle.Top, Height = S(56), Padding = new Padding(S(16), S(12), S(16), S(4)), BackColor = Theme.Page };
            var left = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Page };
            var title = new Label { Text = "バッテリー劣化レコーダー", AutoSize = true, Font = new Font(Theme.FontName, 14f, FontStyle.Bold), ForeColor = Theme.Text, Margin = new Padding(0, 0, S(16), 0) };
            _battery.Width = S(260);
            _battery.Margin = new Padding(0, S(6), 0, 0);
            _battery.Visible = false;
            left.Controls.Add(title);
            left.Controls.Add(_battery);
            var right = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Theme.Page };
            foreach (var b in new[] { _record, _report, _folder })
            {
                b.AutoSize = true;
                b.MinimumSize = new Size(S(110), S(32));
                b.Margin = new Padding(S(6), 0, 0, 0);
                b.FlatStyle = FlatStyle.System;
                right.Controls.Add(b);
            }
            _record.Font = new Font(Font, FontStyle.Bold);
            top.Controls.Add(left);
            top.Controls.Add(right);

            // タイル
            _tiles.Padding = new Padding(S(16), S(8), S(16), S(12));
            _tiles.Controls.AddRange(new Control[] { _tHealth, _tWear, _tFull, _tCycle, _tPace, _t80 });

            // グラフ + 履歴
            var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Theme.Page };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 42));

            var chartBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), BackColor = Theme.Border, Margin = new Padding(S(16), 0, S(16), S(10)) };
            chartBorder.Controls.Add(_chart);
            split.Controls.Add(chartBorder, 0, 0);

            var gridBorder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), BackColor = Theme.Border, Margin = new Padding(S(16), 0, S(16), 0) };
            SetupGrid();
            gridBorder.Controls.Add(_grid);
            split.Controls.Add(gridBorder, 0, 1);

            // 下部バー: 自動記録 + 状態
            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                WrapContents = true,
                Padding = new Padding(S(14), S(8), S(14), S(10)),
                BackColor = Theme.Page,
            };
            _auto.Margin = new Padding(S(2), S(5), S(6), 0);
            var atLabel = new Label { Text = "時刻", AutoSize = true, Margin = new Padding(S(4), S(7), S(4), 0) };
            _at.Width = S(80);
            _at.Value = DateTime.Today.AddHours(12);
            _autoNote.Margin = new Padding(S(8), S(7), S(24), 0);
            _status.Margin = new Padding(S(8), S(7), 0, 0);
            bottom.Controls.AddRange(new Control[] { _auto, atLabel, _at, _autoNote, _status });

            // Dock は後に追加したものから先に配置される
            Controls.Add(split);
            Controls.Add(_tiles);
            Controls.Add(top);
            Controls.Add(bottom);
        }

        private void SetupGrid()
        {
            var g = _grid;
            g.ReadOnly = true;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.RowHeadersVisible = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.MultiSelect = false;
            g.BackgroundColor = Theme.Surface;
            g.BorderStyle = BorderStyle.None;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.GridColor = Theme.Border;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersDefaultCellStyle.BackColor = Theme.Surface;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Text2;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Surface;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(0xE3, 0xEE, 0xFB);
            g.DefaultCellStyle.SelectionForeColor = Theme.Text;
            g.DefaultCellStyle.ForeColor = Theme.Text;
            g.RowTemplate.Height = S(26);

            void Col(string name, string header, float weight, bool right)
            {
                var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable };
                if (right) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                c.HeaderCell.Style.Alignment = right ? DataGridViewContentAlignment.MiddleRight : DataGridViewContentAlignment.MiddleLeft;
                g.Columns.Add(c);
            }
            Col("t", "日時", 150, false);
            Col("state", "状態", 90, false);
            Col("h", "健全性 (%)", 80, true);
            Col("full", "満充電容量 (mWh)", 110, true);
            Col("design", "設計容量 (mWh)", 110, true);
            Col("cycle", "サイクル数", 80, true);
            Col("charge", "充電残量 (%)", 90, true);
            Col("src", "取得元", 110, false);
        }

        // ---- データ表示 -------------------------------------------------------

        private void LoadHistory(string selectId)
        {
            try
            {
                _history = Csv.Load(Program.CsvPath);
            }
            catch (Exception ex)
            {
                _history = new List<Dictionary<string, string>>();
                ShowError(this, ex);
            }
            var ids = _history.Select(r => r["BatteryId"]).Distinct().ToList();
            string current = selectId ?? (_battery.SelectedItem as string);
            _suppress = true;
            _battery.BeginUpdate();
            _battery.Items.Clear();
            foreach (var id in ids) _battery.Items.Add(id);
            _battery.EndUpdate();
            _battery.Visible = ids.Count > 1;
            if (ids.Count > 0) _battery.SelectedIndex = Math.Max(0, ids.IndexOf(current));
            _suppress = false;
            ShowBattery();

            var last = _history.Select(r => Csv.ParseTime(r["Timestamp"])).Where(t => t != null).DefaultIfEmpty(null).Max();
            _status.Text = last == null
                ? "記録 0 件"
                : $"最終記録: {last.Value.ToString("yyyy/MM/dd HH:mm", Inv)}（全 {_history.Count} 件）";
        }

        private void ShowBattery()
        {
            string id = _battery.SelectedItem as string;
            var rows = _history.Where(r => r["BatteryId"] == id)
                .OrderBy(r => Csv.ParseTime(r["Timestamp"]) ?? DateTime.MinValue).ToList();
            var tr = Trend.From(rows);
            var last = rows.LastOrDefault();
            double? h = tr.Latest?.Health;

            string N(double? v, string f) => v == null ? "—" : v.Value.ToString(f, Inv);
            string Signed(double v) => (v >= 0 ? "+" : "−") + Math.Abs(v).ToString("0.0", Inv);

            _tHealth.Value = h == null ? "—" : N(h, "0.0") + "%";
            _tHealth.StatusHealth = h;
            _tHealth.Sub = Commands.HealthLabel(h);
            _tWear.Value = h == null ? "—" : N(100 - h, "0.0") + "%";

            double? full = last == null ? null : Csv.ParseNum(last["FullChargeCapacity_mWh"]);
            double? design = last == null ? null : Csv.ParseNum(last["DesignCapacity_mWh"]);
            double? cycle = last == null ? null : Csv.ParseNum(last["CycleCount"]);
            _tFull.Value = N(full, "#,0");
            _tFull.Sub = design == null ? "mWh" : "mWh / 設計 " + N(design, "#,0") + " mWh";
            _tCycle.Value = N(cycle, "#,0");

            _tPace.Value = tr.PerYear == null ? "—" : Signed(tr.PerYear.Value);
            _tPace.Sub = tr.PerYear == null ? "記録が 14 日分たまると表示" : "ポイント / 年（近似直線）";
            _t80.Value = tr.Estimated80 == null ? "—" : tr.Estimated80.Value.ToString("yyyy/MM", Inv);
            _t80.Sub = tr.Estimated80 != null ? "近似直線からの参考値" : (h != null && h < 80 ? "すでに 80% 未満" : "算出できるデータ不足");
            foreach (Control t in _tiles.Controls) t.Invalidate();

            _chart.SetData(rows
                .Select(r => new { t = Csv.ParseTime(r["Timestamp"]), h = Csv.ParseNum(r["HealthPercent"]), r })
                .Where(x => x.t != null && x.h != null)
                .Select(x => new ChartPoint
                {
                    Time = x.t.Value,
                    Health = x.h.Value,
                    Full = Csv.ParseNum(x.r["FullChargeCapacity_mWh"]),
                    Cycle = Csv.ParseNum(x.r["CycleCount"]),
                }));

            _grid.SuspendLayout();
            _grid.Rows.Clear();
            foreach (var r in Enumerable.Reverse(rows))
            {
                double? rh = Csv.ParseNum(r["HealthPercent"]);
                _grid.Rows.Add(r["Timestamp"], rh == null ? "" : Commands.HealthLabel(rh), r["HealthPercent"],
                    Fmt(r["FullChargeCapacity_mWh"]), Fmt(r["DesignCapacity_mWh"]), Fmt(r["CycleCount"]), r["ChargePercent"], r["Source"]);
            }
            _grid.ResumeLayout();
        }

        private static string Fmt(string s)
        {
            var v = Csv.ParseNum(s);
            return v == null ? "" : v.Value.ToString("#,0", Inv);
        }

        // ---- 操作 -------------------------------------------------------------

        private async Task RecordAsync()
        {
            _record.Enabled = false;
            UseWaitCursor = true;
            _status.Text = "バッテリー情報を取得しています...";
            try
            {
                var records = await Task.Run(() => BatteryReader.GetRecords());
                if (records.Count == 0)
                    throw new InvalidOperationException("バッテリーが見つかりませんでした (デスクトップ PC、またはドライバーが情報を提供していない可能性があります)。");
                Csv.Append(Program.CsvPath, records);
                Commands.LogRecords(records);
                LoadHistory(records[0]["BatteryId"]);
                var r = records[0];
                _status.Text = $"記録しました（健全性 {Or(r["HealthPercent"])}%） — " + _status.Text;
            }
            catch (Exception ex)
            {
                Log.Write("エラー: " + ex.Message);
                LoadHistory(null);
                ShowError(this, ex);
            }
            finally
            {
                UseWaitCursor = false;
                _record.Enabled = true;
            }
        }

        private static string Or(string s) => string.IsNullOrEmpty(s) ? "不明" : s;

        private void LoadAutoState()
        {
            string time = null;
            try { time = Scheduler.GetTime(); } catch { }
            _suppress = true;
            _auto.Checked = time != null;
            if (!string.IsNullOrEmpty(time) && DateTime.TryParseExact(time, "HH:mm", Inv, DateTimeStyles.None, out var t))
                _at.Value = DateTime.Today.Add(t.TimeOfDay);
            _suppress = false;
            _autoNote.Text = time != null ? "（ログオン時にも、その日まだ記録していなければ記録）" : "";
        }

        private void ApplyAuto()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                string at = _at.Value.ToString("HH:mm", Inv);
                if (_auto.Checked)
                {
                    bool withLogon = Commands.DoInstall(at, out _, out string warning);
                    _autoNote.Text = withLogon ? "（ログオン時にも、その日まだ記録していなければ記録）" : "（PC が起動していなかった日は次回起動時に記録）";
                    _status.Text = Commands.InstallMessage(withLogon, at);
                    if (warning != null) MessageBox.Show(this, warning, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else
                {
                    Commands.DoUninstall();
                    _autoNote.Text = "";
                    _status.Text = "自動記録を解除しました（記録済みデータは残っています）";
                }
            }
            catch (Exception ex)
            {
                ShowError(this, ex);
                LoadAutoState();
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex) { ShowError(this, ex); }
        }

        private static void ShowError(IWin32Window owner, Exception ex)
        {
            Log.Write("エラー: " + ex.Message);
            MessageBox.Show(owner, ex.Message, "バッテリー劣化レコーダー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _atTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
