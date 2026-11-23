using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SynScanControl
{
    /// <summary>
    /// SharpCap 風のヒストグラムストレッチ操作部。グラフの下の ▲ 3 つ（黒・中間・白）をドラッグし、
    /// 「自動」で中央値から自動ストレッチ、「リセット」で無変換に戻す。
    /// 横軸は 16bit の値で、黒・白と明るい画素が収まる範囲に自動で拡大する（2 の累乗で切り替え）。
    /// </summary>
    internal sealed class HistogramStretchControl : UserControl
    {
        private readonly DisplayStretch stretch;
        private readonly Panel graph = new DoubleBufferedPanel { Dock = DockStyle.Top, Height = 150 };
        private readonly Button buttonAuto = new Button { Text = "自動", Width = 60 };
        private readonly Button buttonReset = new Button { Text = "リセット", Width = 70 };
        private readonly CheckBox checkFull = new CheckBox { Text = "全域", AutoSize = true };
        private readonly Label labelValues = new Label { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        private readonly Timer timer = new Timer { Interval = 250 };

        private int[] hist;
        private int histTotal;
        private long shownVersion = -1;
        private int range = 65536;      // 横軸の右端（値）
        private int dragging = -1;      // 0 黒、1 中間、2 白

        private const int MarkerH = 12, PadX = 8;

        /// <summary>利用者が黒・中間・白を変えた（保存のため）。</summary>
        public event Action UserChanged;

        public HistogramStretchControl(DisplayStretch stretch)
        {
            this.stretch = stretch;
            Height = 190;
            var row = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(2, 2, 0, 0), WrapContents = false };
            row.Controls.AddRange(new Control[] { buttonAuto, buttonReset, checkFull, labelValues });
            Controls.Add(row);
            Controls.Add(graph);

            graph.Paint += (s, e) => PaintGraph(e.Graphics);
            graph.MouseDown += OnDown;
            graph.MouseMove += OnMove;
            graph.MouseUp += (s, e) => { if (dragging >= 0) { dragging = -1; RaiseUser(); } };
            buttonAuto.Click += (s, e) => { if (stretch.Auto()) RaiseUser(); else labelValues.Text = "画像がまだありません"; };
            buttonReset.Click += (s, e) => { stretch.Reset(); RaiseUser(); };
            checkFull.CheckedChanged += (s, e) => { UpdateRange(); graph.Invalidate(); };
            stretch.Changed += OnStretchChanged;
            timer.Tick += (s, e) => Poll();
            VisibleChanged += (s, e) => timer.Enabled = Visible;
            UpdateLabel();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { stretch.Changed -= OnStretchChanged; timer.Dispose(); }
            base.Dispose(disposing);
        }

        private void OnStretchChanged()
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke((Action)(() => { UpdateRange(); UpdateLabel(); graph.Invalidate(); })); } catch (InvalidOperationException) { }
        }

        private void RaiseUser()
        {
            var h = UserChanged;
            if (h != null) h();
        }

        private void Poll()
        {
            long v = stretch.HistogramVersion;
            if (v == shownVersion) return;
            shownVersion = v;
            int[] h; int t;
            if (!stretch.CopyHistogram(out h, out t)) return;
            hist = h; histTotal = t;
            UpdateRange();
            graph.Invalidate();
        }

        private void UpdateRange()
        {
            if (checkFull.Checked) { range = 65536; return; }
            // 白（リセット中の 65535 は除く）と、明るい側 0.1% を除いた画素が入る範囲
            int top = stretch.White < 65535 ? stretch.White : 0;
            if (hist != null && histTotal > 0)
            {
                long need = (long)Math.Ceiling(histTotal * 0.999), acc = 0;
                for (int v = 0; v < hist.Length; v++) { acc += hist[v]; if (acc >= need) { top = Math.Max(top, v); break; } }
            }
            else if (top == 0) top = 65535;
            int want = Math.Max(256, (int)(top * 1.15));
            int r = 256;
            while (r < want && r < 65536) r <<= 1;
            range = r;
        }

        private void UpdateLabel()
        {
            labelValues.Text = string.Format("黒 {0}  中間 {1:0.000}  白 {2}", stretch.Black, stretch.Mid, stretch.White);
        }

        // ---------------------------------------------------------------- 描画

        private RectangleF PlotRect()
        {
            return new RectangleF(PadX, 4, graph.ClientSize.Width - 2 * PadX, graph.ClientSize.Height - 8 - MarkerH);
        }

        private float XOf(double value) { var r = PlotRect(); return r.Left + (float)(value / range) * r.Width; }
        private double ValueOf(float x) { var r = PlotRect(); return (x - r.Left) / r.Width * range; }

        private void PaintGraph(Graphics g)
        {
            g.Clear(DarkTheme.Field);
            var r = PlotRect();
            using (var p = new Pen(DarkTheme.Border)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            if (r.Width < 10 || r.Height < 10) return;

            // ヒストグラム（縦軸は対数）
            if (hist != null && histTotal > 0)
            {
                int cols = (int)r.Width;
                var sums = new double[cols];
                double peak = 0;
                for (int c = 0; c < cols; c++)
                {
                    int v0 = (int)((long)c * range / cols), v1 = (int)((long)(c + 1) * range / cols);
                    if (v1 <= v0) v1 = v0 + 1;
                    long s = 0;
                    for (int v = v0; v < v1 && v < hist.Length; v++) s += hist[v];
                    sums[c] = s > 0 ? Math.Log10(1 + s) : 0;
                    peak = Math.Max(peak, sums[c]);
                }
                if (peak > 0)
                    using (var b = new SolidBrush(Color.FromArgb(150, 170, 190)))
                        for (int c = 0; c < cols; c++)
                        {
                            float hh = (float)(sums[c] / peak) * (r.Height - 2);
                            if (hh > 0) g.FillRectangle(b, r.Left + c, r.Bottom - hh, 1, hh);
                        }
            }

            // 変換の曲線
            int bl = stretch.Black, wh = stretch.White;
            double mid = stretch.Mid;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var pts = new PointF[(int)r.Width + 1];
            for (int i = 0; i < pts.Length; i++)
            {
                double v = (double)i / (pts.Length - 1) * range;
                double y = DisplayStretch.Mtf((v - bl) / (double)(wh - bl), mid);
                pts[i] = new PointF(r.Left + i, r.Bottom - (float)y * r.Height);
            }
            using (var p = new Pen(Color.FromArgb(230, 190, 60), 1.5f)) g.DrawLines(p, pts);

            // つまみ
            DrawMarker(g, XOf(bl), Color.FromArgb(20, 20, 20));
            DrawMarker(g, XOf(bl + mid * (wh - bl)), Color.FromArgb(128, 128, 128));
            DrawMarker(g, XOf(wh), Color.White);

            using (var b = new SolidBrush(DarkTheme.Dim))
                g.DrawString(range.ToString(), Font, b, r.Right - 40, r.Top + 2);
        }

        private void DrawMarker(Graphics g, float x, Color fill)
        {
            var r = PlotRect();
            float y = r.Bottom + 2;
            var tri = new[] { new PointF(x, y), new PointF(x - 6, y + MarkerH - 2), new PointF(x + 6, y + MarkerH - 2) };
            using (var b = new SolidBrush(fill)) g.FillPolygon(b, tri);
            using (var p = new Pen(DarkTheme.Fore)) g.DrawPolygon(p, tri);
        }

        // ---------------------------------------------------------------- ドラッグ

        private void OnDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int bl = stretch.Black, wh = stretch.White;
            float[] xs = { XOf(bl), XOf(bl + stretch.Mid * (wh - bl)), XOf(wh) };
            int best = -1; float bestD = 10;
            for (int i = 0; i < 3; i++)
            {
                float d = Math.Abs(e.X - xs[i]);
                if (d <= bestD) { bestD = d; best = i; }
            }
            dragging = best;
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (dragging < 0) return;
            int v = (int)Math.Round(Math.Max(0, Math.Min(65535, ValueOf(e.X))));
            int bl = stretch.Black, wh = stretch.White;
            double mid = stretch.Mid;
            switch (dragging)
            {
                case 0: stretch.Set(Math.Min(v, wh - 1), wh, mid); break;
                case 2: stretch.Set(bl, Math.Max(v, bl + 1), mid); break;
                case 1: stretch.Set(bl, wh, (v - bl) / (double)(wh - bl)); break;
            }
        }

        private sealed class DoubleBufferedPanel : Panel
        {
            public DoubleBufferedPanel() { DoubleBuffered = true; ResizeRedraw = true; }
        }
    }
}
