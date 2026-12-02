using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace BatteryHealthRecorder.Gui
{
    internal static class Theme
    {
        public static readonly Color Page = Color.FromArgb(0xF5, 0xF5, 0xF5);
        public static readonly Color Surface = Color.White;
        public static readonly Color Border = Color.FromArgb(0xE3, 0xE3, 0xE3);
        public static readonly Color Text = Color.FromArgb(0x19, 0x19, 0x19);
        public static readonly Color Text2 = Color.FromArgb(0x66, 0x66, 0x66);
        public static readonly Color Grid = Color.FromArgb(0xEC, 0xEC, 0xEC);
        public static readonly Color Axis = Color.FromArgb(0xC4, 0xC4, 0xC4);
        public static readonly Color Ref = Color.FromArgb(0x8C, 0x8C, 0x8C);
        public static readonly Color Series = Color.FromArgb(0x25, 0x7D, 0xE0);
        public static readonly Color Good = Color.FromArgb(0x0A, 0xAC, 0x23);
        public static readonly Color Warn = Color.FromArgb(0xD2, 0x8E, 0x05);
        public static readonly Color Crit = Color.FromArgb(0xDC, 0x3C, 0x3D);

        private static float _dpi;

        /// <summary>画面の拡大率 (96 DPI = 1.0)。マニフェストで System DPI aware にしている。</summary>
        public static float Dpi
        {
            get
            {
                if (_dpi == 0)
                {
                    try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) _dpi = g.DpiX / 96f; }
                    catch { _dpi = 1f; }
                    if (_dpi <= 0) _dpi = 1f;
                }
                return _dpi;
            }
        }

        public static Color StatusColor(double? h) =>
            h == null ? Text2 : h >= 80 ? Good : h >= 60 ? Warn : Crit;

        public static string FontName
        {
            get
            {
                string name = SystemFonts.MessageBoxFont?.Name;
                return string.IsNullOrEmpty(name) ? "Yu Gothic UI" : name;
            }
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>状態アイコン (良好 ✓ / 劣化 ▲ / 交換推奨 ✕ / 不明 ○)。色だけに頼らず形でも区別する。</summary>
        public static void DrawStatusIcon(Graphics g, double? h, RectangleF r)
        {
            var c = StatusColor(h);
            float w = r.Width;
            using (var white = new Pen(Color.White, Math.Max(1.5f, w / 8)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (h == null)
                {
                    using (var pen = new Pen(c, Math.Max(1f, w / 10))) g.DrawEllipse(pen, r.X + 1, r.Y + 1, w - 2, w - 2);
                }
                else if (h >= 80)
                {
                    using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
                    g.DrawLines(white, new[] { new PointF(r.X + w * .28f, r.Y + w * .52f), new PointF(r.X + w * .43f, r.Y + w * .67f), new PointF(r.X + w * .72f, r.Y + w * .36f) });
                }
                else if (h >= 60)
                {
                    using (var b = new SolidBrush(c))
                        g.FillPolygon(b, new[] { new PointF(r.X + w / 2, r.Y), new PointF(r.Right, r.Bottom), new PointF(r.X, r.Bottom) });
                    using (var dark = new Pen(Text, Math.Max(1.5f, w / 9)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawLine(dark, r.X + w / 2, r.Y + w * .38f, r.X + w / 2, r.Y + w * .64f);
                        g.DrawLine(dark, r.X + w / 2, r.Y + w * .80f, r.X + w / 2, r.Y + w * .81f);
                    }
                }
                else
                {
                    using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
                    g.DrawLine(white, r.X + w * .33f, r.Y + w * .33f, r.X + w * .67f, r.Y + w * .67f);
                    g.DrawLine(white, r.X + w * .67f, r.Y + w * .33f, r.X + w * .33f, r.Y + w * .67f);
                }
            }
        }
    }

    /// <summary>数値を 1 つ見せるタイル</summary>
    internal sealed class Tile : Control
    {
        public string Caption = "", Value = "—", Sub = "";
        public bool Hero;
        public bool ShowStatus;
        public double? StatusHealth;

        public Tile()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Page;
        }

        private float S(float v) => v * Theme.Dpi;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.RoundRect(r, S(8)))
            using (var bg = new SolidBrush(Theme.Surface))
            using (var pen = new Pen(Theme.Border))
            {
                g.FillPath(bg, path);
                g.DrawPath(pen, path);
            }

            float x = S(12), y = S(8);
            using (var fCap = new Font(Theme.FontName, 9f))
            using (var fVal = new Font(Theme.FontName, Hero ? 20f : 15f, FontStyle.Bold))
            using (var fSub = new Font(Theme.FontName, 8.5f))
            using (var bText = new SolidBrush(Theme.Text))
            using (var bText2 = new SolidBrush(Theme.Text2))
            {
                var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
                float w = Width - x * 2;
                g.DrawString(Caption, fCap, bText2, new RectangleF(x, y, w, fCap.GetHeight(g) + 2), fmt);
                y += fCap.GetHeight(g) + S(2);
                g.DrawString(Value, fVal, bText, new RectangleF(x - S(2), y, w + S(2), fVal.GetHeight(g) + 2), fmt);
                y += fVal.GetHeight(g) + S(2);
                float sx = x;
                if (ShowStatus)
                {
                    float iz = S(13);
                    Theme.DrawStatusIcon(g, StatusHealth, new RectangleF(x, y + (fSub.GetHeight(g) - iz) / 2, iz, iz));
                    sx += iz + S(5);
                }
                using (var fSubBold = new Font(Theme.FontName, 8.5f, ShowStatus ? FontStyle.Bold : FontStyle.Regular))
                    g.DrawString(Sub, fSubBold, ShowStatus ? bText : bText2, new RectangleF(sx, y, Width - sx - x, fSub.GetHeight(g) + 2), fmt);
            }
        }
    }

    /// <summary>タイルを幅に合わせて折り返して並べるパネル (高さは自動)</summary>
    internal sealed class TilePanel : Panel
    {
        public int TileMinWidth = 150, TileHeight = 88, Gap = 10;

        public TilePanel()
        {
            BackColor = Theme.Page;
            DoubleBuffered = true;
        }

        private int S(int v) => (int)Math.Round(v * Theme.Dpi);

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            var tiles = Controls.Cast<Control>().Where(c => c.Visible).ToList();
            int avail = ClientSize.Width - Padding.Horizontal;
            int gap = S(Gap), minW = S(TileMinWidth), h = S(TileHeight);
            if (tiles.Count == 0 || avail <= 0) return;
            int cols = Math.Max(1, Math.Min(tiles.Count, (avail + gap) / (minW + gap)));
            int rows = (tiles.Count + cols - 1) / cols;
            int w = (avail - gap * (cols - 1)) / cols;
            for (int i = 0; i < tiles.Count; i++)
            {
                int c = i % cols, r = i / cols;
                tiles[i].SetBounds(Padding.Left + c * (w + gap), Padding.Top + r * (h + gap), w, h);
            }
            int needed = Padding.Vertical + rows * h + (rows - 1) * gap;
            if (Height != needed) Height = needed;
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            PerformLayout();
        }
    }

    internal sealed class ChartPoint
    {
        public DateTime Time;
        public double Health;
        public double? Full, Cycle;
    }

    /// <summary>健全性 (%) の推移グラフ。80% の破線、マウスで各記録の値を表示。</summary>
    internal sealed class HealthChart : Control
    {
        private List<ChartPoint> _pts = new List<ChartPoint>();
        private int _hover = -1;

        public HealthChart()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Surface;
        }

        public void SetData(IEnumerable<ChartPoint> pts)
        {
            _pts = pts.OrderBy(p => p.Time).ToList();
            _hover = -1;
            Invalidate();
        }

        private float S(float v) => v * Theme.Dpi;

        private RectangleF Plot => new RectangleF(S(52), S(36), Math.Max(10, Width - S(52) - S(44)), Math.Max(10, Height - S(36) - S(32)));

        private void Domain(out double x0, out double x1, out double y0, out double y1)
        {
            x0 = _pts.Min(p => p.Time.Ticks);
            x1 = _pts.Max(p => p.Time.Ticks);
            if (x1 - x0 < TimeSpan.TicksPerDay) { x0 -= TimeSpan.TicksPerDay / 2; x1 += TimeSpan.TicksPerDay / 2; }
            y0 = Math.Floor(Math.Min(75, _pts.Min(p => p.Health)) / 5) * 5;
            y1 = Math.Ceiling(Math.Max(100, _pts.Max(p => p.Health)) / 5) * 5;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Surface);

            using (var fTitle = new Font(Theme.FontName, 9.5f))
            using (var fAxis = new Font(Theme.FontName, 8.5f))
            using (var bText2 = new SolidBrush(Theme.Text2))
            {
                g.DrawString("健全性 (%) の推移　— 破線は交換目安の 80%", fTitle, bText2, S(12), S(10));

                if (_pts.Count == 0)
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString("まだ記録がありません。「今すぐ記録」を押してください。", fTitle, bText2, ClientRectangle, sf);
                    return;
                }

                var pr = Plot;
                Domain(out double x0, out double x1, out double y0, out double y1);
                float SX(double t) => pr.Left + (float)((t - x0) / (x1 - x0)) * pr.Width;
                float SY(double v) => pr.Top + (float)((y1 - v) / (y1 - y0)) * pr.Height;

                var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
                double step = (y1 - y0) > 40 ? 10 : 5;
                using (var grid = new Pen(Theme.Grid))
                    for (double v = y0; v <= y1 + 1e-9; v += step)
                    {
                        g.DrawLine(grid, pr.Left, SY(v), pr.Right, SY(v));
                        g.DrawString(v.ToString("0", CultureInfo.InvariantCulture) + "%", fAxis, bText2, new RectangleF(0, SY(v) - S(10), pr.Left - S(8), S(20)), right);
                    }
                using (var axis = new Pen(Theme.Axis)) g.DrawLine(axis, pr.Left, pr.Bottom, pr.Right, pr.Bottom);

                // x 軸ラベル
                int tickCount = Math.Max(2, Math.Min(6, (int)(pr.Width / S(120))));
                var ticks = _pts.Count == 1 ? new[] { (double)_pts[0].Time.Ticks }
                    : Enumerable.Range(0, tickCount).Select(i => x0 + (x1 - x0) * i / (tickCount - 1)).ToArray();
                for (int i = 0; i < ticks.Length; i++)
                {
                    string label = new DateTime((long)ticks[i]).ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
                    var size = g.MeasureString(label, fAxis);
                    float tx = SX(ticks[i]);
                    float lx = _pts.Count == 1 ? tx - size.Width / 2 : i == 0 ? tx : i == ticks.Length - 1 ? tx - size.Width : tx - size.Width / 2;
                    g.DrawString(label, fAxis, bText2, lx, pr.Bottom + S(6));
                }

                // 80% の目安線
                if (80 >= y0 && 80 <= y1)
                {
                    using (var refPen = new Pen(Theme.Ref, 1) { DashPattern = new[] { 4f, 4f } })
                        g.DrawLine(refPen, pr.Left, SY(80), pr.Right, SY(80));
                    g.DrawString("80%", fAxis, bText2, pr.Right + S(6), SY(80) - fAxis.GetHeight(g) / 2);
                }

                // 折れ線
                var pts = _pts.Select(p => new PointF(SX(p.Time.Ticks), SY(p.Health))).ToArray();
                if (pts.Length > 1)
                    using (var line = new Pen(Theme.Series, S(2)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLines(line, pts);
                if (pts.Length <= 60)
                {
                    float r = S(4);
                    using (var fill = new SolidBrush(Theme.Series))
                    using (var ring = new Pen(Theme.Surface, S(2)))
                        foreach (var p in pts)
                        {
                            g.FillEllipse(fill, p.X - r, p.Y - r, r * 2, r * 2);
                            g.DrawEllipse(ring, p.X - r, p.Y - r, r * 2, r * 2);
                        }
                }

                // ホバー
                if (_hover >= 0 && _hover < _pts.Count)
                {
                    var hp = pts[_hover];
                    var cp = _pts[_hover];
                    using (var cross = new Pen(Theme.Axis)) g.DrawLine(cross, hp.X, pr.Top, hp.X, pr.Bottom);
                    float r = S(5);
                    using (var fill = new SolidBrush(Theme.Series)) g.FillEllipse(fill, hp.X - r, hp.Y - r, r * 2, r * 2);
                    using (var ring = new Pen(Theme.Surface, S(2))) g.DrawEllipse(ring, hp.X - r, hp.Y - r, r * 2, r * 2);

                    string[] lines =
                    {
                        cp.Time.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture),
                        "健全性 " + cp.Health.ToString("0.0", CultureInfo.InvariantCulture) + "%",
                        "満充電容量 " + (cp.Full == null ? "—" : cp.Full.Value.ToString("#,0", CultureInfo.InvariantCulture) + " mWh"),
                        "サイクル数 " + (cp.Cycle == null ? "—" : cp.Cycle.Value.ToString("#,0", CultureInfo.InvariantCulture)),
                    };
                    using (var fTip = new Font(Theme.FontName, 9f))
                    using (var bText = new SolidBrush(Theme.Text))
                    {
                        float lh = fTip.GetHeight(g) + S(2);
                        float tw = lines.Max(l => g.MeasureString(l, fTip).Width) + S(20);
                        float th = lh * lines.Length + S(14);
                        float tx = hp.X + S(12);
                        if (tx + tw > Width - S(4)) tx = hp.X - tw - S(12);
                        float ty = Math.Max(S(4), Math.Min(Height - th - S(4), hp.Y - th / 2));
                        var tr = new RectangleF(tx, ty, tw, th);
                        using (var path = Theme.RoundRect(tr, S(6)))
                        using (var bg = new SolidBrush(Theme.Surface))
                        using (var border = new Pen(Theme.Border))
                        using (var shadow = new SolidBrush(Color.FromArgb(28, 0, 0, 0)))
                        {
                            g.TranslateTransform(0, S(2));
                            g.FillPath(shadow, path);
                            g.ResetTransform();
                            g.FillPath(bg, path);
                            g.DrawPath(border, path);
                        }
                        for (int i = 0; i < lines.Length; i++)
                            g.DrawString(lines[i], fTip, i == 0 ? bText2 : bText, tx + S(10), ty + S(7) + lh * i);
                    }
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_pts.Count == 0) return;
            var pr = Plot;
            int idx = -1;
            if (e.X >= pr.Left - S(10) && e.X <= pr.Right + S(10) && e.Y >= pr.Top - S(10) && e.Y <= pr.Bottom + S(10))
            {
                Domain(out double x0, out double x1, out _, out _);
                double best = double.MaxValue;
                for (int i = 0; i < _pts.Count; i++)
                {
                    float px = pr.Left + (float)((_pts[i].Time.Ticks - x0) / (x1 - x0)) * pr.Width;
                    double d = Math.Abs(px - e.X);
                    if (d < best) { best = d; idx = i; }
                }
            }
            if (idx != _hover) { _hover = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != -1) { _hover = -1; Invalidate(); }
        }
    }
}
