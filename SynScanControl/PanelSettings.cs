// PanelSettings.cs
// U4（docs/UI_REDESIGN.md §12）: ISS 追尾パネルの位置・大きさ・最前面を %APPDATA%\SynScanControl\panel.txt に残す。
// 形式は 1 行 1 項目の key=value（Left=, Top=, Width=, Height=, Topmost=）。# で始まる行はコメント。
// 値は WPF の単位（このアプリは DPI 非対応なので、Screen の座標と同じ）。読み書きは UI のスレッドだけ。
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SynScanControl
{
    public sealed class PanelSettings
    {
        /// <summary>位置と大きさが読めたか（読めなければ既定の位置にする）。</summary>
        public bool HasBounds;
        public double Left, Top, Width, Height;
        public bool Topmost;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SynScanControl", "panel.txt");
            }
        }

        /// <summary>読む。ファイルが無い・壊れているときは既定値（HasBounds = false、Topmost = false）。</summary>
        public static PanelSettings Load()
        {
            var r = new PanelSettings();
            try
            {
                if (!File.Exists(FilePath)) return r;
                double l = double.NaN, t = double.NaN, w = double.NaN, h = double.NaN;
                foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "Left": l = D(v); break;
                        case "Top": t = D(v); break;
                        case "Width": w = D(v); break;
                        case "Height": h = D(v); break;
                        case "Topmost": r.Topmost = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    }
                }
                if (!double.IsNaN(l) && !double.IsNaN(t) && w > 0 && h > 0)
                {
                    r.Left = l; r.Top = t; r.Width = w; r.Height = h;
                    r.HasBounds = true;
                }
            }
            catch { r = new PanelSettings(); }
            return r;
        }

        /// <summary>書く（失敗しても何もしない）。</summary>
        public void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# SynScanControl: ISS 追尾パネルの位置と大きさ（閉じたときに保存）");
                if (HasBounds)
                {
                    sb.AppendLine(string.Format(Inv, "Left={0:0}", Left));
                    sb.AppendLine(string.Format(Inv, "Top={0:0}", Top));
                    sb.AppendLine(string.Format(Inv, "Width={0:0}", Width));
                    sb.AppendLine(string.Format(Inv, "Height={0:0}", Height));
                }
                sb.AppendLine("Topmost=" + (Topmost ? "1" : "0"));

                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch { }
        }

        private static double D(string s)
        {
            double x;
            return double.TryParse(s, NumberStyles.Float, Inv, out x) && !double.IsInfinity(x) ? x : double.NaN;
        }
    }
}
