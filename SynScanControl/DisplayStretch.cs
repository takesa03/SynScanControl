using System;
using System.Globalization;

namespace SynScanControl
{
    /// <summary>
    /// 表示だけのヒストグラムストレッチ（黒・中間・白）。検出・録画には影響しない。
    /// 値は 16bit の単位（0〜65535）。8bit の画像は 256 倍して同じ単位で扱う。
    /// 変換表は差し替え式なので、プレビューのスレッドから鍵なしで読める。
    /// </summary>
    internal sealed class DisplayStretch
    {
        /// <summary>ガイドカメラの表示に使う。メインは SharpCap 側で調整するのでストレッチしない。</summary>
        public static readonly DisplayStretch Guide = new DisplayStretch();

        public static DisplayStretch For(VideoRole role) { return role == VideoRole.Guide ? Guide : null; }

        public const int Max = 65535;
        private const double MinMid = 0.001, MaxMid = 0.999;

        private readonly object sync = new object();
        private int black, white = Max;
        private double mid = 0.5;
        private volatile byte[] lut;

        // 最新のヒストグラム（65536 段。間引いて数える）
        private readonly int[] hist = new int[Max + 1];
        private int histTotal;
        private long histVersion;

        /// <summary>黒・中間・白が変わった（どのスレッドからも来る）。</summary>
        public event Action Changed;

        public DisplayStretch() { lut = BuildLut(black, white, mid); }

        public int Black { get { lock (sync) return black; } }
        public int White { get { lock (sync) return white; } }
        public double Mid { get { lock (sync) return mid; } }
        public byte[] Lut { get { return lut; } }

        public void Set(int b, int w, double m)
        {
            b = Math.Max(0, Math.Min(Max - 1, b));
            w = Math.Max(b + 1, Math.Min(Max, w));
            m = Math.Max(MinMid, Math.Min(MaxMid, m));
            lock (sync)
            {
                if (b == black && w == white && Math.Abs(m - mid) < 1e-9) return;
                black = b; white = w; mid = m;
                lut = BuildLut(b, w, m);
            }
            var h = Changed;
            if (h != null) h();
        }

        public void Reset() { Set(0, Max, 0.5); }

        /// <summary>SharpCap / PixInsight の自動ストレッチと同じ考え方: 中央値と散らばりから黒を、中央値が 1/4 の明るさになるよう中間を決める。</summary>
        public bool Auto()
        {
            int[] h; int total;
            if (!CopyHistogram(out h, out total) || total == 0) return false;
            int median = Percentile(h, total, 0.5);
            // MAD（中央値からの差の中央値）
            var dev = new int[Max + 1];
            for (int v = 0; v <= Max; v++) if (h[v] != 0) dev[Math.Abs(v - median)] += h[v];
            int mad = Percentile(dev, total, 0.5);
            double sigma = Math.Max(1.4826 * mad, 16);
            int b = (int)Math.Max(0, median - 2.8 * sigma);
            int top = Percentile(h, total, 0.9999);
            int w = Math.Max(b + 64, Math.Min(Max, top));
            double x = (median - b) / (double)(w - b);
            const double target = 0.25;
            double m = x <= 0 ? 0.5 : x * (1 - target) / (x - 2 * target * x + target);
            Set(b, w, m);
            return true;
        }

        private static int Percentile(int[] h, int total, double p)
        {
            long need = (long)Math.Ceiling(total * p), acc = 0;
            for (int v = 0; v < h.Length; v++) { acc += h[v]; if (acc >= need) return v; }
            return h.Length - 1;
        }

        /// <summary>中間調の変換（PixInsight の MTF）。m = 0.5 で直線。</summary>
        public static double Mtf(double x, double m)
        {
            if (x <= 0) return 0;
            if (x >= 1) return 1;
            return (m - 1) * x / ((2 * m - 1) * x - m);
        }

        private static byte[] BuildLut(int b, int w, double m)
        {
            var t = new byte[Max + 1];
            double span = w - b;
            for (int v = 0; v <= Max; v++)
            {
                double y = Mtf((v - b) / span, m);
                t[v] = (byte)Math.Round(y * 255);
            }
            return t;
        }

        // ---------------------------------------------------------------- ヒストグラム

        /// <summary>プレビューのスレッドから、表示したフレームのヒストグラムを入れる。</summary>
        public void PutHistogram(int[] h, int total)
        {
            lock (hist)
            {
                Array.Copy(h, hist, hist.Length);
                histTotal = total;
                histVersion++;
            }
        }

        public long HistogramVersion { get { lock (hist) return histVersion; } }

        public bool CopyHistogram(out int[] h, out int total)
        {
            lock (hist)
            {
                total = histTotal;
                if (histVersion == 0) { h = null; return false; }
                h = (int[])hist.Clone();
                return true;
            }
        }

        // ---------------------------------------------------------------- 保存形式 "黒,白,中間"

        public string ToText()
        {
            lock (sync) return string.Format(CultureInfo.InvariantCulture, "{0},{1},{2:0.#####}", black, white, mid);
        }

        public void FromText(string s)
        {
            if (string.IsNullOrEmpty(s)) { Reset(); return; }
            var p = s.Split(',');
            int b, w; double m;
            if (p.Length == 3 && int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out b)
                && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out w)
                && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out m))
                Set(b, w, m);
            else Reset();
        }
    }
}
