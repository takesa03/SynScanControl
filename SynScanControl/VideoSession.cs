// VideoSession.cs
// U1（docs/UI_REDESIGN.md §6.2）: 映像源 1 つ分の処理を画面から切り離したもの。役割（ガイド / メイン）ごとに 1 つ。
// 映像源の開閉、保存してある設定の適用（ROI、fps 上限、露出など）、照準点と補正の目標、ISS 検出の ON/OFF、
// 検出結果の受け取り（全フレーム。統計、CSV ログ、DetectionBus への公開）、録画、模擬カメラとの接点（ISimView）。
// 画面（FormGuideCamera、今後の ISS 追尾パネル）はこれを共有し、プレビューの描画だけを自分で行う。
// 公開メソッドは UI スレッドから呼ぶこと（TryGetTarget と TrySimSetObject は除く）。失敗は例外で返す。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace SynScanControl
{
    public sealed class VideoSession : ISimView
    {
        // ---------------------------------------------------------------- 役割ごとの登録

        private static readonly Dictionary<VideoRole, VideoSession> sessions = new Dictionary<VideoRole, VideoSession>();

        /// <summary>役割の映像セッション（無ければ作る。開いているとは限らない）。どのスレッドからでも呼べる。</summary>
        public static VideoSession Get(VideoRole role)
        {
            lock (sessions)
            {
                VideoSession s;
                if (!sessions.TryGetValue(role, out s)) { s = new VideoSession(role); sessions[role] = s; }
                return s;
            }
        }

        /// <summary>すべての映像源を閉じる（アプリの終了時）。</summary>
        public static void CloseAll()
        {
            List<VideoSession> list;
            lock (sessions) list = new List<VideoSession>(sessions.Values);
            foreach (var s in list) { try { s.Close(); } catch { } }
        }

        private VideoSession(VideoRole role) { this.role = role; }

        // ---------------------------------------------------------------- 状態

        private readonly VideoRole role;
        private VideoSourceSettings settings = new VideoSourceSettings();
        private readonly HashSet<GcControl> supported = new HashSet<GcControl>();
        private string roiWarning = "", sizeWarning = "";

        public VideoRole Role { get { return role; } }
        public string RoleName { get { return role == VideoRole.Main ? "メイン" : "ガイド"; } }

        /// <summary>開いている映像源（無ければ null）。フレームの読み出し（GetFrame）と統計（GetStats）は画面が直接使う。</summary>
        public GuideCamera Camera { get; private set; }
        public bool IsOpen { get { return Camera != null; } }

        /// <summary>映像源ごとに保存する設定。書き換えたら Save() を呼ぶこと（このクラスのメソッドは自分で呼ぶ）。</summary>
        public VideoSourceSettings Settings { get { return settings; } }

        /// <summary>表示中の ROI（ビニング後の座標）。</summary>
        public int RoiX { get; private set; }
        public int RoiY { get; private set; }
        public int RoiW { get; private set; }
        public int RoiH { get; private set; }
        public int Bin { get; private set; } = 1;

        /// <summary>利用者に知らせたいこと（保存してあった ROI を設定できない、ウィンドウの大きさが違う）。無ければ空。</summary>
        public string Warning
        {
            get { return roiWarning.Length > 0 && sizeWarning.Length > 0 ? roiWarning + "  " + sizeWarning : roiWarning + sizeWarning; }
        }

        /// <summary>映像源を開いた後（UI スレッド）。</summary>
        public event Action Opened;
        /// <summary>映像源を閉じる直前（UI スレッド）。画面はここでプレビューのスレッドを止めること。</summary>
        public event Action Closing;
        /// <summary>開閉、ROI、照準点、検出の ON/OFF・設定、ログ、録画、警告が変わった（UI スレッド）。</summary>
        public event Action Changed;

        private void RaiseChanged() { var h = Changed; if (h != null) h(); }

        public bool Supports(GcControl c) { return supported.Contains(c); }

        // ---------------------------------------------------------------- 映像源の ID

        public static bool IsCameraId(string id)
        {
            return !(id.StartsWith("WIN:") || id.StartsWith("SER:") || id.StartsWith("SIM:"));
        }

        public static string Describe(string id)
        {
            if (id.StartsWith("WIN:title=")) return "ウィンドウ「" + id.Substring(10) + "」";
            if (id.StartsWith("WIN:")) return "ウィンドウ " + id.Substring(4);
            if (id.StartsWith("SER:")) return "SER " + Path.GetFileName(id.Substring(4));
            return id;
        }

        /// <summary>この役割で最近使った映像源の ID。</summary>
        public IEnumerable<string> Recent() { return VideoSourceSettings.Recent(role.ToString()); }

        // ---------------------------------------------------------------- 開閉

        /// <summary>映像源を開き、保存してある設定と検出の ON/OFF を戻す。開いていたものは先に閉じる。失敗したら閉じた状態で例外。</summary>
        public void Open(string id)
        {
            Close();
            var cam = new GuideCamera(id);
            try
            {
                Camera = cam;
                settings = VideoSourceSettings.Get(id);
                roiWarning = sizeWarning = "";
                supported.Clear();
                foreach (var c in new[] { GcControl.ExposureUs, GcControl.Gain, GcControl.UsbTraffic, GcControl.PlaySpeed, GcControl.BitDepth })
                {
                    GcControlCaps cc;
                    if (cam.TryGetControlCaps(c, out cc)) supported.Add(c);
                }
                ApplySavedSettings();
                ApplyDetect();
                UpdateTarget();
                StartDetectThread();
                VideoSourceSettings.AddRecent(role.ToString(), id);
            }
            catch
            {
                Close();
                throw;
            }
            var h = Opened;
            if (h != null) h();
            RaiseChanged();
        }

        public void Close()
        {
            if (Camera == null) return;
            // 先に目標を消す（閉じている途中に模擬架台が TryGetTarget → TrySimSetObject しないように）
            lock (detectLock) { targetX = targetY = null; }
            var h = Closing;
            if (h != null) { try { h(); } catch { } }
            StopDetectThread();
            StopDetectLog();
            try { Camera.Dispose(); } catch { }
            Camera = null;
            roiWarning = sizeWarning = "";
            lock (detectLock) { hasDetLast = false; }
            RaiseChanged();
        }

        /// <summary>保存してあった ROI、fps 上限、露出などを映像源に設定する。</summary>
        private void ApplySavedSettings()
        {
            var cam = Camera;
            cam.SetFpsLimit(Math.Min(1000, Math.Max(0, settings.FpsLimit)));
            if (settings.ExposureUs.HasValue && Supports(GcControl.ExposureUs)) TrySet(GcControl.ExposureUs, settings.ExposureUs.Value);
            if (settings.Gain.HasValue && Supports(GcControl.Gain)) TrySet(GcControl.Gain, settings.Gain.Value);
            if (settings.UsbTraffic.HasValue && Supports(GcControl.UsbTraffic)) TrySet(GcControl.UsbTraffic, settings.UsbTraffic.Value);
            if (settings.PlaySpeed.HasValue && Supports(GcControl.PlaySpeed)) TrySet(GcControl.PlaySpeed, settings.PlaySpeed.Value);
            // ビット深度: 保存値、なければガイドカメラは 16bit（ストレッチしても階調が粗くならない）
            GcControlCaps bc;
            if (cam.TryGetControlCaps(GcControl.BitDepth, out bc) && bc.writable != 0)
            {
                int bits = settings.BitDepth ?? (role == VideoRole.Guide && bc.maxValue >= 16 ? 16 : 8);
                if (bits == 16 && bc.maxValue >= 16) TrySet(GcControl.BitDepth, 16);
            }
            var st = DisplayStretch.For(role);
            if (st != null) st.FromText(settings.Stretch);
            if (settings.HasRoi)
            {
                try { cam.SetRoi(settings.RoiX, settings.RoiY, settings.RoiW, settings.RoiH, settings.Bin); }
                catch (GuideCameraException ex) { roiWarning = "保存してあった ROI を設定できません: " + ex.Message; }
            }
            RefreshRoi();
            CheckSourceSize(cam.Caps.maxWidth, cam.Caps.maxHeight);
        }

        private void TrySet(GcControl c, double v)
        {
            try { Camera.SetControl(c, v); } catch (GuideCameraException) { }
        }

        /// <summary>設定を保存し、補正の目標を決め直す（照準点・ROI が変わったらすぐ反映する）。</summary>
        public void Save()
        {
            if (Camera == null) return;
            VideoSourceSettings.Put(Camera.Id, settings);
            UpdateTarget();
        }

        // ---------------------------------------------------------------- 取得・制御項目・ROI

        public bool IsStreaming
        {
            get { try { return Camera != null && Camera.GetStats().streaming != 0; } catch { return false; } }
        }

        public void Start() { if (Camera != null) { Camera.Start(); RaiseChanged(); } }
        public void Stop() { if (Camera != null) { Camera.Stop(); RaiseChanged(); } }

        /// <summary>制御項目（露出 µs、ゲインなど）を設定して保存する。</summary>
        public void SetControl(GcControl c, double value)
        {
            if (Camera == null) return;
            Camera.SetControl(c, value);
            switch (c)
            {
                case GcControl.ExposureUs: settings.ExposureUs = value; break;
                case GcControl.Gain: settings.Gain = value; break;
                case GcControl.UsbTraffic: settings.UsbTraffic = value; break;
                case GcControl.PlaySpeed: settings.PlaySpeed = value; break;
                case GcControl.BitDepth: settings.BitDepth = (int)value; break;
            }
            Save();
        }

        /// <summary>表示のストレッチを保存する（ヒストグラム操作部で変えたとき）。</summary>
        public void SaveStretch()
        {
            var st = DisplayStretch.For(role);
            if (Camera == null || st == null) return;
            settings.Stretch = st.ToText();
            VideoSourceSettings.Put(Camera.Id, settings);
        }

        public void SetFpsLimit(double fps)
        {
            if (Camera == null) return;
            Camera.SetFpsLimit(fps);
            settings.FpsLimit = fps;
            Save();
        }

        /// <summary>ROI を設定する。save なら実際に設定された値（倍数に丸めた値）を保存する。</summary>
        public void ApplyRoi(int x, int y, int w, int h, int bin, bool save = true)
        {
            if (Camera == null) return;
            Camera.SetRoi(x, y, w, h, bin);
            RefreshRoi();
            if (save)
            {
                var caps = Camera.RefreshCaps();
                settings.HasRoi = true;
                settings.RoiX = RoiX; settings.RoiY = RoiY; settings.RoiW = RoiW; settings.RoiH = RoiH; settings.Bin = Bin;
                settings.SourceW = caps.maxWidth; settings.SourceH = caps.maxHeight;
                Save();
                roiWarning = sizeWarning = "";
            }
            RaiseChanged();
        }

        /// <summary>
        /// 幅と高さ（ビニング後）を指定し、中心を保ったまま ROI を変える。中心は照準点（あれば）、無ければ今の ROI の中心。
        /// センサーからはみ出すときは中に収まるように寄せる（そのときだけ中心がずれる）。w/h が 0 なら全画面。
        /// </summary>
        public void ApplyRoiCentered(int w, int h, int bin, bool save = true)
        {
            if (Camera == null) return;
            if (bin < 1) bin = 1;
            var caps = Camera.Caps;
            int fullW = caps.maxWidth / bin, fullH = caps.maxHeight / bin;
            if (w <= 0 || h <= 0 || w > fullW || h > fullH) { w = Math.Min(w <= 0 ? fullW : w, fullW); h = Math.Min(h <= 0 ? fullH : h, fullH); }
            double cx, cy; // 全画面座標（ビニング前）
            RoiCenter(out cx, out cy);
            int x = (int)Math.Round(cx / bin - w / 2.0), y = (int)Math.Round(cy / bin - h / 2.0);
            x = Math.Max(0, Math.Min(fullW - w, x));
            y = Math.Max(0, Math.Min(fullH - h, y));
            ApplyRoi(x, y, w, h, bin, save);
        }

        /// <summary>
        /// ウィンドウの取り込み（SharpCap）で、カメラの画像が写っている範囲を探して ROI にする（メインの「範囲を自動判定」）。
        /// SharpCap の枠・ボタン・余白は色が平らで、カメラの画像は雑音で必ず細かく揺らぐ。隣の画素と値が違う画素
        /// （ざらつき）が多い行と列の、いちばん長い連続区間を画像の範囲とする（列 → 行 → 列 と絞り込む）。
        /// 見つからなければ ROI を元に戻して false。
        /// </summary>
        public bool AutoDetectImageArea(out string message)
        {
            message = null;
            if (Camera == null) { message = "映像源が開いていません。"; return false; }
            if (!IsStreaming) Start();
            int ox = RoiX, oy = RoiY, ow = RoiW, oh = RoiH, ob = Bin;
            ApplyRoi(0, 0, 0, 0, 1, false);
            var caps = Camera.RefreshCaps();
            byte[] buf = null;
            GcFrameInfo f = new GcFrameInfo();
            bool got = false;
            var sw = Stopwatch.StartNew();
            // ROI を変えた直後は古い大きさのフレームが残っているので、全体の大きさのものが来るまで待つ
            while (sw.ElapsedMilliseconds < 3000)
            {
                if (Camera.GetFrame(ref buf, out f, f.frameNo, 500) && f.width == caps.maxWidth && f.height == caps.maxHeight) { got = true; break; }
            }
            if (!got || f.channels != 1 || f.bpp != 8)
            {
                ApplyRoi(ox, oy, ow, oh, ob, false);
                message = got ? "この映像の形式には対応していません。" : "映像が届きません（SharpCap が最小化されていないか確認してください）。";
                return false;
            }
            int w = f.width, h = f.height;
            // ざらつき: 右・下の画素と値が違う
            var rough = new bool[w * h];
            for (int y = 0; y < h - 1; y++)
                for (int x = 0; x < w - 1; x++)
                {
                    int i = y * w + x;
                    rough[i] = buf[i] != buf[i + 1] || buf[i] != buf[i + w];
                }
            int x0 = 0, x1 = w, y0 = 0, y1 = h;
            for (int pass = 0; pass < 2; pass++)
            {
                var cols = new double[w];
                for (int x = 0; x < w; x++) { int c = 0; for (int y = y0; y < y1; y++) if (rough[y * w + x]) c++; cols[x] = (double)c / Math.Max(1, y1 - y0); }
                LongestRun(cols, 0.6, out x0, out x1);
                var rows = new double[h];
                for (int y = 0; y < h; y++) { int c = 0; for (int x = x0; x < x1; x++) if (rough[y * w + x]) c++; rows[y] = (double)c / Math.Max(1, x1 - x0); }
                LongestRun(rows, 0.6, out y0, out y1);
            }
            int rw = x1 - x0, rh = y1 - y0;
            if (rw < w / 8 || rh < h / 8)
            {
                ApplyRoi(ox, oy, ow, oh, ob, false);
                message = "カメラの画像の範囲を見つけられませんでした。SharpCap で画像が表示されているか確認し、「領域をドラッグで選ぶ」で指定してください。";
                return false;
            }
            // 端の 1 画素は境界の線のことがあるので内側に寄せる
            x0 += 2; y0 += 2; rw -= 4; rh -= 4;
            ApplyRoi(x0, y0, rw, rh, 1);
            message = string.Format("範囲 x {0}、y {1}、{2}x{3} を取り込みます（ウィンドウ {4}x{5}）。ずれていれば数値か「領域をドラッグで選ぶ」で直してください。",
                RoiX, RoiY, RoiW, RoiH, w, h);
            return true;
        }

        /// <summary>v[i] ≥ th が続くいちばん長い区間 [start, end)。短い途切れ（3 画素まで、文字や照準線）は続いているとみなす。</summary>
        private static void LongestRun(double[] v, double th, out int start, out int end)
        {
            start = end = 0;
            int s = -1, gap = 0, lastOk = -1;
            for (int i = 0; i <= v.Length; i++)
            {
                bool ok = i < v.Length && v[i] >= th;
                if (ok)
                {
                    if (s < 0) s = i;
                    gap = 0; lastOk = i;
                }
                else if (s >= 0)
                {
                    gap++;
                    if (gap > 3 || i == v.Length)
                    {
                        if (lastOk + 1 - s > end - start) { start = s; end = lastOk + 1; }
                        s = -1; gap = 0;
                    }
                }
            }
        }

        /// <summary>中央基準で ROI を変えるときの中心（全画面座標）。照準点、無ければ今の ROI の中心、それも無ければセンサーの中心。</summary>
        public void RoiCenter(out double cx, out double cy)
        {
            if (settings.HasAim) { cx = settings.AimX; cy = settings.AimY; return; }
            if (RoiW > 0 && RoiH > 0) { cx = (RoiX + RoiW / 2.0) * Bin; cy = (RoiY + RoiH / 2.0) * Bin; return; }
            var caps = Camera.Caps;
            cx = caps.maxWidth / 2.0; cy = caps.maxHeight / 2.0;
        }

        private void RefreshRoi()
        {
            int x, y, w, h, b;
            Camera.GetRoi(out x, out y, out w, out h, out b);
            RoiX = x; RoiY = y; RoiW = w; RoiH = h; Bin = Math.Max(1, b);
        }

        /// <summary>ROI を決めたときと取り込み元の大きさが違えば警告にする（FR-M4）。警告が変わったら true。</summary>
        public bool CheckSourceSize(int w, int h)
        {
            string s = "";
            if (Camera != null && Camera.IsWindowSource && settings.SourceW > 0 && w > 0 && (w != settings.SourceW || h != settings.SourceH))
                s = string.Format("ウィンドウの大きさが、領域を決めたとき（{0}x{1}）と違います（現在 {2}x{3}）。取り込み領域と表示倍率を確認してください。",
                    settings.SourceW, settings.SourceH, w, h);
            if (s == sizeWarning) return false;
            sizeWarning = s;
            return true;
        }

        // ---------------------------------------------------------------- 照準点と補正の目標

        /// <summary>照準点を全画面座標（ビニング前）で設定して保存する（FR-V7）。</summary>
        public void SetAim(double fullX, double fullY)
        {
            if (Camera == null) return;
            settings.HasAim = true;
            settings.AimX = fullX;
            settings.AimY = fullY;
            Save();
            RaiseChanged();
        }

        public void SetAimToCenter()
        {
            SetAim((RoiX + RoiW / 2.0) * Bin, (RoiY + RoiH / 2.0) * Bin);
        }

        /// <summary>補正の目標（全画面座標）。照準点があればそれ、メインで照準点が無ければ表示中の ROI の中心（UI スレッド）。</summary>
        public bool GetTarget(out double tx, out double ty)
        {
            tx = ty = 0;
            if (settings.HasAim) { tx = settings.AimX; ty = settings.AimY; return true; }
            if (role == VideoRole.Main && RoiW > 0 && RoiH > 0)
            {
                tx = (RoiX + RoiW / 2.0) * Bin;
                ty = (RoiY + RoiH / 2.0) * Bin;
                return true;
            }
            return false;
        }

        /// <summary>検出スレッドとログが使う目標を、現在の照準点・ROI から決め直す（UI スレッド）。</summary>
        public void UpdateTarget()
        {
            double tx, ty;
            bool ok = GetTarget(out tx, out ty);
            lock (detectLock) { targetX = ok ? tx : (double?)null; targetY = ok ? ty : (double?)null; }
        }

        /// <summary>補正の目標（全画面座標）。どのスレッドからでも呼べる（ISimView）。</summary>
        public bool TryGetTarget(out double tx, out double ty)
        {
            lock (detectLock)
            {
                tx = targetX ?? 0; ty = targetY ?? 0;
                return Camera != null && targetX.HasValue && targetY.HasValue;
            }
        }

        /// <summary>模擬カメラの点の位置を指定する（模擬架台から）。模擬カメラが開いていなければ false（ISimView）。</summary>
        public bool TrySimSetObject(double x, double y, double sigma, double amplitude, int visible)
        {
            var cam = Camera;
            if (cam == null || !cam.IsSimulator) return false;
            try { return cam.SimSetObject(x, y, sigma, amplitude, visible); }
            catch (ObjectDisposedException) { return false; }
            catch (GuideCameraException) { return false; }
        }

        // ---------------------------------------------------------------- 検出（Phase 3）

        private Thread detectThread;
        private volatile bool detectRun;
        private readonly object detectLock = new object();
        private int detOk, detLow, detNone;
        private double detProcSum, detProcMax, detConfSum;
        private GcDetection detLast;            // detectLock
        private bool hasDetLast;                // detectLock
        private StreamWriter detLog;            // detectLock
        private double? targetX, targetY;       // detectLock

        /// <summary>ガイドは点状（POINT）、メインは広がった像（EXTENDED）。</summary>
        public GcDetectMode DetectMode { get { return role == VideoRole.Main ? GcDetectMode.Extended : GcDetectMode.Point; } }

        public GcDetectParams DefaultDetectParams { get { return GuideCamera.DefaultDetectParams(DetectMode); } }

        /// <summary>保存してある検出設定（無ければ既定値）。不正な値が保存されていたら既定値に戻す。</summary>
        public GcDetectParams DetectParams
        {
            get
            {
                var p = DefaultDetectParams;
                try { return p.With(settings.DetectParams); }
                catch (ArgumentException) { return p; }
                catch (FormatException) { return p; }
            }
        }

        public void SetDetectParams(GcDetectParams p)
        {
            settings.DetectParams = p.ToText();
            Save();
            ApplyDetect();
            RaiseChanged();
        }

        /// <summary>
        /// いま映っている映像から検出の設定を決める（「自動調整」）。いちばん明るい像（準備中は近くの恒星、本番は ISS）を
        /// ゆるい条件で探し、その明るさと大きさから閾値・面積を決める。像が見つからなければ message に理由を入れて false。
        /// 追跡の項目（移動量など）は current のまま。
        /// </summary>
        public bool SuggestDetectParams(GcDetectParams current, out GcDetectParams result, out string message)
        {
            result = current;
            message = null;
            if (Camera == null) { message = "映像源が開いていません。"; return false; }
            if (!IsStreaming) { message = "取得を開始してから押してください。"; return false; }
            byte[] buf = null;
            GcFrameInfo f;
            if (!Camera.GetFrame(ref buf, out f, 0, 1500)) { message = "映像が届きません。"; return false; }
            if (f.channels != 1 || (f.bpp != 8 && f.bpp != 16)) { message = "この映像の形式（カラーなど）には対応していません。"; return false; }

            int n = f.width * f.height;
            var img = new byte[n];
            int shift = 0;
            if (f.bpp == 16)
            {
                // 検出中なら DLL が使っているシフト量に合わせる（閾値が同じ明るさの尺度になる）
                GcDetection last;
                if (settings.DetectOn && Camera.GetDetection(out last, 0, 0) && last.detShift > 0) shift = last.detShift;
                else shift = ChooseShift16(buf, n);
                for (int i = 0; i < n; i++)
                {
                    int v = (buf[2 * i] | (buf[2 * i + 1] << 8)) >> shift;
                    img[i] = (byte)(v > 255 ? 255 : v);
                }
            }
            else Buffer.BlockCopy(buf, 0, img, 0, n);

            // ゆるい条件で、いちばん明るい像を探す
            var probe = current;
            probe.minContrast = 3; probe.sigma = 4; probe.minPeak = 0; probe.minArea = 1; probe.maxArea = 0;
            probe.minConfidence = 0; probe.confirmFrames = 1; probe.edgeMargin = 0;
            var d = GuideCamera.DetectImage(probe, img, f.width, f.height, f.width);
            if (d.Status == GcDetStatus.None || d.area <= 0)
            {
                message = string.Format("像が見つかりません（背景 {0:0}、ノイズ {1:0.0}）。恒星を視野に入れ、露出かゲインを上げてください。", d.background, d.noise);
                return false;
            }
            double contrast = d.peak - d.background;
            if (contrast < 6 * Math.Max(1, d.noise))
            {
                message = string.Format("見つかった像が暗すぎます（コントラスト {0:0}、ノイズ {1:0.0}）。露出かゲインを上げてください。", contrast, d.noise);
                return false;
            }
            var r = current;
            // 閾値: 見えている像のコントラストの 3 割（雑音の 4 倍は下回らない）。本番の ISS はこれより明るいので必ず越える
            r.minContrast = (int)Math.Round(Math.Max(4 * d.noise, Math.Min(120, contrast * 0.3)));
            if (r.minContrast < 3) r.minContrast = 3;
            r.sigma = 5;
            // 最大輝度の下限: 今の像の芯の半分。ホットピクセルや淡い星は落とす
            r.minPeak = (int)Math.Round(Math.Min(250, d.background + contrast * 0.5));
            // 面積: 今の像の 1/4 以上（小さな雑音を捨てる）、上限は十分大きく（ISS は恒星より大きく写る）
            r.minArea = Math.Max(1, d.area / 4);
            if (r.mode == (int)GcDetectMode.Point) r.maxArea = Math.Max(2000, d.area * 50);
            r.minConfidence = Math.Min(current.minConfidence > 0 ? current.minConfidence : 0.5, 0.5);
            result = r;
            message = string.Format("像: 明るさ {0}（背景 {1:0}、ノイズ {2:0.0}）、面積 {3} 画素{4}。",
                d.peak, d.background, d.noise, d.area, shift > 0 ? string.Format("、16bit→8bit シフト {0}", shift) : "");
            return true;
        }

        /// <summary>16bit の映像を 8bit にするシフト量（DLL と同じ考え方: 明るい 5 画素が 8bit の上の方に来るように。下限 4）。</summary>
        private static int ChooseShift16(byte[] buf, int n)
        {
            var hist = new int[65536 >> 4];
            for (int i = 0; i < n; i++) hist[(buf[2 * i] | (buf[2 * i + 1] << 8)) >> 4]++;
            int acc = 0, level = 0;
            for (int v = hist.Length - 1; v >= 0; v--) { acc += hist[v]; if (acc >= 5) { level = (v << 4) | 15; break; } }
            int sh = 4;
            while (sh < 8 && (level >> sh) > 255) sh++;
            return sh;
        }

        /// <summary>ISS 検出の ON/OFF（映像源ごとに保存）。</summary>
        public bool DetectOn
        {
            get { return settings.DetectOn; }
            set
            {
                if (Camera == null || settings.DetectOn == value) return;
                settings.DetectOn = value;
                Save();
                ApplyDetect();
                RaiseChanged();
            }
        }

        private void ApplyDetect()
        {
            if (Camera == null) return;
            var p = settings.DetectOn ? DetectParams : GuideCamera.DefaultDetectParams(GcDetectMode.Off);
            Camera.SetDetect(p);
            lock (detectLock) { detOk = detLow = detNone = 0; detProcSum = detProcMax = detConfSum = 0; hasDetLast = false; }
        }

        /// <summary>検出ログ（CSV）の保存先。記録していなければ null。</summary>
        public string DetectLogPath { get; private set; }

        public string DefaultDetectLogName
        {
            get { return string.Format("detect_{0}_{1:yyyyMMdd_HHmmss}.csv", role == VideoRole.Main ? "main" : "guide", DateTime.Now); }
        }

        public static string LogDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SynScanControl", "logs"); }
        }

        public void StartDetectLog(string path)
        {
            if (Camera == null) return;
            StopDetectLog();
            var w = new StreamWriter(path, false, new UTF8Encoding(true));
            w.WriteLine("# " + Describe(Camera.Id) + "  " + RoleName + "  検出設定 " + DetectParams.ToText());
            w.WriteLine(GcDetection.CsvHeader);
            lock (detectLock) { detLog = w; }
            DetectLogPath = path;
            UpdateTarget();
            RaiseChanged();
        }

        public void StopDetectLog()
        {
            lock (detectLock)
            {
                if (detLog != null) { try { detLog.Dispose(); } catch { } detLog = null; }
            }
            if (DetectLogPath != null) { DetectLogPath = null; RaiseChanged(); }
        }

        private void StartDetectThread()
        {
            detectRun = true;
            detectThread = new Thread(DetectLoop) { IsBackground = true, Name = "DetectResults" };
            detectThread.Start();
        }

        private void StopDetectThread()
        {
            detectRun = false;
            if (detectThread != null) { detectThread.Join(1000); detectThread = null; }
        }

        /// <summary>検出結果を全フレーム分受け取り、統計を数え、ログに書き、制御部へ渡す。</summary>
        private void DetectLoop()
        {
            var cam = Camera;
            long last = 0;
            while (detectRun)
            {
                GcDetection d;
                try
                {
                    if (!cam.GetDetection(out d, last, 300)) continue;
                }
                catch (ObjectDisposedException) { return; }
                catch (Exception) { Thread.Sleep(200); continue; }
                last = d.frameNo;
                bool hasTarget;
                double tx, ty;
                lock (detectLock)
                {
                    hasTarget = targetX.HasValue && targetY.HasValue;
                    tx = hasTarget ? targetX.Value : 0;
                    ty = hasTarget ? targetY.Value : 0;
                    if (d.Status == GcDetStatus.Ok) { detOk++; detConfSum += d.confidence; }
                    else if (d.Status == GcDetStatus.Low) detLow++;
                    else detNone++;
                    detProcSum += d.procMs;
                    detProcMax = Math.Max(detProcMax, d.procMs);
                    detLast = d;
                    hasDetLast = true;
                    if (detLog != null)
                    {
                        try { detLog.WriteLine(d.ToCsv(targetX, targetY)); }
                        catch (IOException) { try { detLog.Dispose(); } catch { } detLog = null; }
                    }
                }
                // Phase 4: 自動センタリングの制御部へ渡す（この検出スレッドで呼ぶ。重い処理はしないこと）
                DetectionBus.Publish(role, d, hasTarget, tx, ty);
            }
        }

        /// <summary>直近（前回の呼び出しから）の検出の内訳と処理時間（FR-V8、NFR-5）。読んだら数え直す（UI スレッド、1 秒ごと）。</summary>
        public string TakeDetectStatsLine()
        {
            if (!settings.DetectOn) return "検出 停止中";
            int ok, low, none; double procSum, procMax, confSum; GcDetection last; bool has; bool logging;
            lock (detectLock)
            {
                ok = detOk; low = detLow; none = detNone; procSum = detProcSum; procMax = detProcMax; confSum = detConfSum;
                last = detLast; has = hasDetLast; logging = detLog != null;
                detOk = detLow = detNone = 0; detProcSum = detProcMax = detConfSum = 0;
            }
            int n = ok + low + none;
            string pos = "";
            double tx, ty;
            if (has && last.Status != GcDetStatus.None)
                pos = GetTarget(out tx, out ty)
                    ? string.Format("  最新 ({0:0.0}, {1:0.0}) 誤差 ({2:+0.0;-0.0}, {3:+0.0;-0.0})", last.fullX, last.fullY, last.fullX - tx, last.fullY - ty)
                    : string.Format("  最新 ({0:0.0}, {1:0.0})", last.fullX, last.fullY);
            string log = DetectLogPath != null ? (logging ? "  ログ " + Path.GetFileName(DetectLogPath) : "  ログ 書き込みエラーで停止") : "";
            return string.Format("検出 {0}/秒  OK {1}  低信頼 {2}  なし {3}  信頼度 {4:0.00}  処理 平均 {5:0.00} 最大 {6:0.00} ms{7}{8}",
                n, ok, low, none, ok > 0 ? confSum / ok : 0, n > 0 ? procSum / n : 0, procMax, pos, log);
        }

        // ---------------------------------------------------------------- 録画

        public bool IsRecording
        {
            get { try { return Camera != null && Camera.GetStats().recording != 0; } catch { return false; } }
        }

        public string DefaultRecordName
        {
            get { return string.Format("{0}_{1:yyyyMMdd_HHmmss}.ser", role == VideoRole.Main ? "main" : "guide", DateTime.Now); }
        }

        public static string RecordDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "SynScanControl"); }
        }

        public void StartRecord(string path)
        {
            if (Camera == null) return;
            Camera.StartRecord(path);
            RaiseChanged();
        }

        public void StopRecord()
        {
            if (Camera == null) return;
            Camera.StopRecord();
            RaiseChanged();
        }
    }
}
