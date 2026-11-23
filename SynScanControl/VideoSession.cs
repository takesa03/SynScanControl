// VideoSession.cs
// U1（docs/UI_REDESIGN.md §6.2）: 映像源 1 つ分の処理を画面から切り離したもの。役割（ガイド / メイン）ごとに 1 つ。
// 映像源の開閉、保存してある設定の適用（ROI、fps 上限、露出など）、照準点と補正の目標、ISS 検出の ON/OFF、
// 検出結果の受け取り（全フレーム。統計、CSV ログ、DetectionBus への公開）、録画、模擬カメラとの接点（ISimView）。
// 画面（FormGuideCamera、今後の ISS 追尾パネル）はこれを共有し、プレビューの描画だけを自分で行う。
// 公開メソッドは UI スレッドから呼ぶこと（TryGetTarget と TrySimSetObject は除く）。失敗は例外で返す。
using System;
using System.Collections.Generic;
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
