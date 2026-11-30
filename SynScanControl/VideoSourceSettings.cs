using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace SynScanControl
{
    /// <summary>
    /// 映像源（カメラ ID、ウィンドウ ID、SER ファイル）ごとの設定を保存する（FR-C7、FR-M2）。
    /// 保存先は %APPDATA%\SynScanControl\video_sources.txt。形式は INI に近いテキスト:
    /// <code>
    /// [source]
    /// id=WIN:title=SharpCap
    /// roi=100,80,960,720,1
    /// ...
    /// [recent]
    /// role=Main
    /// id=WIN:title=SharpCap
    /// </code>
    /// 読み書きは UI スレッドからだけ行う。
    /// </summary>
    public class VideoSourceSettings
    {
        public bool HasRoi;
        public int RoiX, RoiY, RoiW, RoiH, Bin = 1;
        /// <summary>ROI を決めたときの取り込み元の大きさ（ウィンドウ取り込みで、大きさの変化を見つけるため）。</summary>
        public int SourceW, SourceH;
        public double FpsLimit = 30;
        /// <summary>照準点。ビニング前の全画面座標（ROI の位置に依存しない）。</summary>
        public bool HasAim;
        public double AimX, AimY;
        public double? ExposureUs, Gain, UsbTraffic, PlaySpeed;
        /// <summary>出力のビット深度（8 / 16）。未設定ならガイドカメラは対応していれば 16。</summary>
        public int? BitDepth;
        /// <summary>表示のストレッチ "黒,白,中間"（ガイドだけ）。</summary>
        public string Stretch;
        /// <summary>ISS の検出（Phase 3）。DetectParams は "minArea=3;sigma=6" の形（GcDetectParams のフィールド名）。</summary>
        public bool DetectOn;
        public string DetectParams;
        /// <summary>ROI の大きさのプリセット（ビニング後の幅と高さ）。利用者が「追加」で登録したもの。</summary>
        public readonly List<Size> RoiPresets = new List<Size>();

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static Dictionary<string, VideoSourceSettings> cache;
        private static List<KeyValuePair<string, string>> recent; // (role, id)、新しい順
        private static List<string> sdkDirs; // 「SDK フォルダ追加…」で選んだフォルダ（[sdk] の dir=）

        /// <summary>保存してある SDK フォルダ（追加した順）。</summary>
        public static List<string> SdkDirs()
        {
            EnsureLoaded();
            return new List<string>(sdkDirs);
        }

        /// <summary>SDK フォルダを覚える（同じフォルダは 1 つだけ）。</summary>
        public static void AddSdkDir(string dir)
        {
            EnsureLoaded();
            if (string.IsNullOrEmpty(dir)) return;
            if (sdkDirs.Exists(d => string.Equals(d, dir, StringComparison.OrdinalIgnoreCase))) return;
            sdkDirs.Add(dir);
            Save();
        }

        public static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SynScanControl", "video_sources.txt");
            }
        }

        public static VideoSourceSettings Get(string id)
        {
            EnsureLoaded();
            VideoSourceSettings s;
            return cache.TryGetValue(id, out s) ? s.Clone() : new VideoSourceSettings();
        }

        public static void Put(string id, VideoSourceSettings s)
        {
            EnsureLoaded();
            cache[id] = s.Clone();
            Save();
        }

        public static List<string> Recent(string role)
        {
            EnsureLoaded();
            var list = new List<string>();
            foreach (var kv in recent) if (kv.Key == role && !list.Contains(kv.Value)) list.Add(kv.Value);
            return list;
        }

        public static void AddRecent(string role, string id)
        {
            EnsureLoaded();
            recent.RemoveAll(kv => kv.Key == role && kv.Value == id);
            recent.Insert(0, new KeyValuePair<string, string>(role, id));
            int n = 0;
            recent.RemoveAll(kv => kv.Key == role && ++n > 10);
            Save();
        }

        public VideoSourceSettings Clone() { return (VideoSourceSettings)MemberwiseClone(); }

        // ---------------------------------------------------------------- 読み書き

        private static void EnsureLoaded()
        {
            if (cache != null) return;
            cache = new Dictionary<string, VideoSourceSettings>();
            recent = new List<KeyValuePair<string, string>>();
            sdkDirs = new List<string>();
            try
            {
                if (!File.Exists(FilePath)) return;
                string section = null, id = null, role = null;
                VideoSourceSettings cur = null;
                foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        section = line.Substring(1, line.Length - 2);
                        id = null; role = null; cur = null;
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                    if (section == "source")
                    {
                        if (k == "id") { id = v; cur = new VideoSourceSettings(); cache[id] = cur; }
                        else if (cur != null) cur.Parse(k, v);
                    }
                    else if (section == "recent")
                    {
                        if (k == "role") role = v;
                        else if (k == "id" && role != null) recent.Add(new KeyValuePair<string, string>(role, v));
                    }
                    else if (section == "sdk")
                    {
                        if (k == "dir" && v.Length > 0 && !sdkDirs.Contains(v)) sdkDirs.Add(v);
                    }
                }
            }
            catch (Exception)
            {
                // 壊れていたら既定値で続ける（次の保存で書き直される）
            }
        }

        private void Parse(string k, string v)
        {
            var p = v.Split(',');
            switch (k)
            {
                case "roi":
                    if (p.Length == 5)
                    {
                        HasRoi = true;
                        RoiX = I(p[0]); RoiY = I(p[1]); RoiW = I(p[2]); RoiH = I(p[3]); Bin = Math.Max(1, I(p[4]));
                    }
                    break;
                case "source": if (p.Length == 2) { SourceW = I(p[0]); SourceH = I(p[1]); } break;
                case "fps": FpsLimit = D(v); break;
                case "aim": if (p.Length == 2) { HasAim = true; AimX = D(p[0]); AimY = D(p[1]); } break;
                case "exposure_us": ExposureUs = D(v); break;
                case "gain": Gain = D(v); break;
                case "usb": UsbTraffic = D(v); break;
                case "play_speed": PlaySpeed = D(v); break;
                case "bits": BitDepth = I(v); break;
                case "stretch": Stretch = v; break;
                case "detect_on": DetectOn = I(v) != 0; break;
                case "detect_params": DetectParams = v; break;
                case "roi_presets":
                    RoiPresets.Clear();
                    foreach (var item in v.Split(';'))
                    {
                        var wh = item.Split('x');
                        int pw, ph;
                        if (wh.Length == 2 && int.TryParse(wh[0], NumberStyles.Integer, Inv, out pw) && int.TryParse(wh[1], NumberStyles.Integer, Inv, out ph) && pw > 0 && ph > 0)
                            RoiPresets.Add(new Size(pw, ph));
                    }
                    break;
            }
        }

        private static void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# SynScanControl 映像源ごとの設定（自動で書き換えられます）");
            foreach (var kv in cache)
            {
                var s = kv.Value;
                sb.AppendLine("[source]");
                sb.AppendLine("id=" + kv.Key);
                if (s.HasRoi) sb.AppendLine(string.Format(Inv, "roi={0},{1},{2},{3},{4}", s.RoiX, s.RoiY, s.RoiW, s.RoiH, s.Bin));
                if (s.SourceW > 0) sb.AppendLine(string.Format(Inv, "source={0},{1}", s.SourceW, s.SourceH));
                sb.AppendLine(string.Format(Inv, "fps={0}", s.FpsLimit));
                if (s.HasAim) sb.AppendLine(string.Format(Inv, "aim={0:0.###},{1:0.###}", s.AimX, s.AimY));
                if (s.ExposureUs.HasValue) sb.AppendLine(string.Format(Inv, "exposure_us={0}", s.ExposureUs.Value));
                if (s.Gain.HasValue) sb.AppendLine(string.Format(Inv, "gain={0}", s.Gain.Value));
                if (s.UsbTraffic.HasValue) sb.AppendLine(string.Format(Inv, "usb={0}", s.UsbTraffic.Value));
                if (s.PlaySpeed.HasValue) sb.AppendLine(string.Format(Inv, "play_speed={0}", s.PlaySpeed.Value));
                if (s.BitDepth.HasValue) sb.AppendLine(string.Format(Inv, "bits={0}", s.BitDepth.Value));
                if (!string.IsNullOrEmpty(s.Stretch)) sb.AppendLine("stretch=" + s.Stretch);
                if (s.DetectOn) sb.AppendLine("detect_on=1");
                if (!string.IsNullOrEmpty(s.DetectParams)) sb.AppendLine("detect_params=" + s.DetectParams);
                if (s.RoiPresets.Count > 0)
                    sb.AppendLine("roi_presets=" + string.Join(";", s.RoiPresets.ConvertAll(z => string.Format(Inv, "{0}x{1}", z.Width, z.Height))));
                sb.AppendLine();
            }
            foreach (var kv in recent)
            {
                sb.AppendLine("[recent]");
                sb.AppendLine("role=" + kv.Key);
                sb.AppendLine("id=" + kv.Value);
            }
            if (sdkDirs.Count > 0)
            {
                sb.AppendLine("[sdk]");
                foreach (var d in sdkDirs) sb.AppendLine("dir=" + d);
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception)
            {
                // 保存できなくても動作は続ける
            }
        }

        private static int I(string s) { int v; return int.TryParse(s.Trim(), NumberStyles.Integer, Inv, out v) ? v : 0; }
        private static double D(string s) { double v; return double.TryParse(s.Trim(), NumberStyles.Float, Inv, out v) ? v : 0; }
    }
}
