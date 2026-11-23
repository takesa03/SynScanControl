using System;

namespace SynScanControl
{
    /// <summary>取得したフレーム（8bit / 16bit、1 チャンネル）を表示用の 8bit 濃淡に詰める。</summary>
    internal static class FrameConvert
    {
        [ThreadStatic] private static int[] histWork;

        /// <summary>
        /// buf の画像を dst（width × height バイト、行の詰め物なし）に入れる。
        /// stretch が null なら 16bit は上位 8bit をそのまま使う。
        /// stretch があれば、その変換表で表示用に変え、ヒストグラムも渡す（縦横 1 画素おきに数える）。
        /// </summary>
        public static void ToGray8(byte[] buf, GcFrameInfo f, byte[] dst, DisplayStretch stretch = null)
        {
            int w = f.width, h = f.height;
            int ch = Math.Max(1, f.channels);
            bool b16 = f.bpp > 8;
            if (stretch == null)
            {
                if (b16)
                {
                    int rowBytes = w * ch * 2;
                    for (int y = 0; y < h; y++)
                    {
                        int s = y * rowBytes + 1, d = y * w;
                        for (int x = 0; x < w; x++, s += ch * 2) dst[d + x] = buf[s];
                    }
                }
                else
                {
                    int rowBytes = w * ch;
                    if (rowBytes == w) Buffer.BlockCopy(buf, 0, dst, 0, w * h);
                    else for (int y = 0; y < h; y++) Buffer.BlockCopy(buf, y * rowBytes, dst, y * w, w);
                }
                return;
            }

            var lut = stretch.Lut;
            var hist = histWork;
            if (hist == null) histWork = hist = new int[DisplayStretch.Max + 1];
            else Array.Clear(hist, 0, hist.Length);
            int total = 0;
            int bpp = b16 ? 2 : 1, step = ch * bpp, row = w * step;
            for (int y = 0; y < h; y++)
            {
                int s = y * row, d = y * w;
                bool countRow = (y & 1) == 0;
                for (int x = 0; x < w; x++, s += step)
                {
                    int v = b16 ? buf[s] | (buf[s + 1] << 8) : buf[s] << 8;
                    dst[d + x] = lut[v];
                    if (countRow && (x & 1) == 0) { hist[v]++; total++; }
                }
            }
            stretch.PutHistogram(hist, total);
        }
    }
}
