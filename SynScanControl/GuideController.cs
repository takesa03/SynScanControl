// GuideController.cs
// Phase 4: 自動センタリングの制御部。
//   ・2 段階のモード（FR-G1）: 捕捉 = ガイド映像の照準点へ寄せる、精密 = メイン映像の中心へ寄せる
//   ・キャリブレーション（FR-G2）: 各軸に既知の角速度を往復で与え、画像の動きから 2x2 行列を求める（ガイド・メイン別々）
//   ・PI 制御（FR-G3）: 不感帯、角速度の上限、送信周期をモードごとに設定。積分は deg/s の単位で持ち、モードをまたいで引き継ぐ
//   ・高度によるゲイン補正（FR-G4）: 経緯台の方位軸の列を cos(高度) / cos(校正時の高度) 倍する
//   ・ON/OFF（FR-G5）、手動優先（FR-G6）、フェイルセーフ（FR-G7）: 止めるときは動かした軸に必ず rate 0 を送る
// 検出結果は DetectionBus.Published（検出スレッド）から受け取る。状態 OK の結果だけを補正に使う。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace SynScanControl
{
    /// <summary>映像入力の役割。設定の「最近使った映像源」と表示の既定値を分ける。</summary>
    public enum VideoRole { Guide, Main }

    public enum AcMode { Off, Acquire, Fine, Hold, Manual, Calibrating, Fault }

    /// <summary>検出結果の受け渡し。映像画面（または試験コンソール）が全フレーム分 Publish し、制御部が受け取る。</summary>
    public static class DetectionBus
    {
        /// <summary>役割、結果、目標があるか、目標の全画面座標。検出スレッドから呼ばれるので重い処理はしないこと。</summary>
        public static event Action<VideoRole, GcDetection, bool, double, double> Published;

        public static void Publish(VideoRole role, GcDetection d, bool hasTarget, double tx, double ty)
        {
            var h = Published;
            if (h != null) { try { h(role, d, hasTarget, tx, ty); } catch { } }
        }
    }

    /// <summary>模擬架台が点を描かせる相手（映像画面、または試験コンソール）。</summary>
    public interface ISimView
    {
        bool TryGetTarget(out double tx, out double ty);
        bool TrySimSetObject(double x, double y, double sigma, double amplitude, int visible);
    }

    /// <summary>手動操作の通知（FR-G6）。方向ボタンを押したら Begin、離したら End を呼ぶ（UI スレッド）。</summary>
    public static class ManualOverride
    {
        private static int count;
        private static long lastEndTicks;
        /// <summary>Begin の中から同期的に呼ばれる。自動補正はここで止める（手動の指令より先に rate 0 を送るため）。</summary>
        public static event Action Began;

        public static bool IsActive { get { return Volatile.Read(ref count) > 0; } }
        public static double SecondsSinceEnd
        {
            get
            {
                long t = Interlocked.Read(ref lastEndTicks);
                return t == 0 ? double.PositiveInfinity : (Stopwatch.GetTimestamp() - t) / (double)Stopwatch.Frequency;
            }
        }

        public static void Begin()
        {
            Interlocked.Increment(ref count);
            var h = Began;
            if (h != null) { try { h(); } catch { } }
        }

        public static void End()
        {
            if (Interlocked.Decrement(ref count) < 0) Interlocked.Exchange(ref count, 0);
            Interlocked.Exchange(ref lastEndTicks, Stopwatch.GetTimestamp());
        }
    }

    /// <summary>画像の動き = J × 架台の角度（列 0 = 軸 0、列 1 = 軸 1、単位 px/deg）。</summary>
    public sealed class Calibration
    {
        public double J00, J01, J10, J11;
        public double AltDeg = double.NaN; // 校正時の高度（FR-G4）
        public DateTime TimeUtc;
        public string Note = "";

        public bool Valid { get { return Math.Abs(Det) > 1e-6 && !double.IsNaN(Det); } }
        public double Det { get { return J00 * J11 - J01 * J10; } }
        public double Scale0 { get { return Math.Sqrt(J00 * J00 + J10 * J10); } }
        public double Scale1 { get { return Math.Sqrt(J01 * J01 + J11 * J11); } }
        public double Angle0 { get { return Math.Atan2(J10, J00) * 180 / Math.PI; } }
        public double Angle1 { get { return Math.Atan2(J11, J01) * 180 / Math.PI; } }
        /// <summary>2 列のなす角（直交なら 90）。</summary>
        public double Orthogonality
        {
            get
            {
                double c = (J00 * J01 + J10 * J11) / Math.Max(1e-12, Scale0 * Scale1);
                return Math.Acos(Math.Max(-1, Math.Min(1, c))) * 180 / Math.PI;
            }
        }

        /// <summary>画素の誤差 (ex, ey) を架台の角度 (a0, a1) [deg] に直す。col0Scale は軸 0 の列に掛ける倍率（高度補正）。</summary>
        public bool ToAngles(double ex, double ey, double col0Scale, out double a0, out double a1)
        {
            double j00 = J00 * col0Scale, j10 = J10 * col0Scale;
            double det = j00 * J11 - J01 * j10;
            a0 = a1 = 0;
            if (Math.Abs(det) < 1e-9) return false;
            a0 = (J11 * ex - J01 * ey) / det;
            a1 = (-j10 * ex + j00 * ey) / det;
            return true;
        }

        public string Describe()
        {
            if (!Valid) return "未校正";
            return string.Format(CultureInfo.InvariantCulture,
                "軸0 {0:0} px/deg（{1:0.00}\"/px）向き {2:+0;-0}°、軸1 {3:0} px/deg（{4:0.00}\"/px）向き {5:+0;-0}°、なす角 {6:0}°{7}{8}",
                Scale0, 3600 / Math.Max(1e-9, Scale0), Angle0, Scale1, 3600 / Math.Max(1e-9, Scale1), Angle1, Orthogonality,
                Det < 0 ? "、反転あり" : "", double.IsNaN(AltDeg) ? "" : string.Format(CultureInfo.InvariantCulture, "、高度 {0:0.0}°", AltDeg));
        }

        public string ToText()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R},{3:R},{4:R},{5:o}", J00, J01, J10, J11, AltDeg, TimeUtc);
        }

        public static Calibration Parse(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var f = s.Split(',');
            if (f.Length < 6) return null;
            var c = new Calibration();
            var inv = CultureInfo.InvariantCulture;
            if (!double.TryParse(f[0], NumberStyles.Float, inv, out c.J00)) return null;
            if (!double.TryParse(f[1], NumberStyles.Float, inv, out c.J01)) return null;
            if (!double.TryParse(f[2], NumberStyles.Float, inv, out c.J10)) return null;
            if (!double.TryParse(f[3], NumberStyles.Float, inv, out c.J11)) return null;
            double.TryParse(f[4], NumberStyles.Float, inv, out c.AltDeg);
            DateTime.TryParse(f[5], inv, DateTimeStyles.RoundtripKind, out c.TimeUtc);
            return c.Valid ? c : null;
        }
    }

    /// <summary>制御の設定（PropertyGrid で編集し、テキストで保存する）。</summary>
    public sealed class ControllerParams
    {
        // 捕捉（ガイド）
        [Category("1 捕捉（ガイド）"), DisplayName("比例ゲイン Kp [1/s]")] public double GuideKp { get; set; } = 0.8;
        [Category("1 捕捉（ガイド）"), DisplayName("積分ゲイン Ki [1/s²]")] public double GuideKi { get; set; } = 0.2;
        [Category("1 捕捉（ガイド）"), DisplayName("不感帯 [px]")] public double GuideDeadbandPx { get; set; } = 1.0;
        [Category("1 捕捉（ガイド）"), DisplayName("角速度の上限 [deg/s]")] public double GuideMaxRate { get; set; } = 0.3;
        [Category("1 捕捉（ガイド）"), DisplayName("送信周期 [ms]")] public double GuidePeriodMs { get; set; } = 100;
        [Category("1 捕捉（ガイド）"), DisplayName("異常とみなす誤差 [px]"), Description("これより大きい誤差の結果は使わない（誤検出対策）。")]
        public double GuideMaxErrorPx { get; set; } = 400;

        // 精密（メイン）
        [Category("2 精密（メイン）"), DisplayName("比例ゲイン Kp [1/s]")] public double MainKp { get; set; } = 0.8;
        [Category("2 精密（メイン）"), DisplayName("積分ゲイン Ki [1/s²]")] public double MainKi { get; set; } = 0.2;
        [Category("2 精密（メイン）"), DisplayName("不感帯 [px]")] public double MainDeadbandPx { get; set; } = 4;
        [Category("2 精密（メイン）"), DisplayName("角速度の上限 [deg/s]")] public double MainMaxRate { get; set; } = 0.05;
        [Category("2 精密（メイン）"), DisplayName("送信周期 [ms]")] public double MainPeriodMs { get; set; } = 100;
        [Category("2 精密（メイン）"), DisplayName("異常とみなす誤差 [px]")] public double MainMaxErrorPx { get; set; } = 1500;

        // モード切替（FR-G1、FR-G7）
        [Category("3 モード切替"), DisplayName("精密へ移る連続検出数"), Description("メインで状態 OK がこのフレーム数続いたら精密へ。小さいほど早く切り替わる（2〜3 がおすすめ）。")]
        public int FineEnterFrames { get; set; } = 2;
        [Category("3 モード切替"), DisplayName("メインに入った後の角速度の上限 [deg/s]"),
         Description("捕捉中でも、メインで目標が見え始めたらこの速さまで落とす（行き過ぎてメインの画角から出ないように）。0 で使わない。")]
        public double ApproachMaxRate { get; set; } = 0.06;
        [Category("3 モード切替"), DisplayName("ガイドの照準をメインの中心に自動で合わせる"),
         Description("精密でメインの中心に合っているとき、ガイドでの目標の位置をガイドの照準点にする。ガイドの照準点がメインの中心とずれていると、捕捉でメインの画角の外に止まってしまうため。")]
        public bool AutoGuideAim { get; set; } = true;
        [Category("3 モード切替"), DisplayName("捕捉へ戻るまでの時間 [s]"), Description("メインでこの時間見失ったら捕捉へ戻る。")]
        public double FineExitSec { get; set; } = 0.5;
        [Category("3 モード切替"), DisplayName("見失い時の惰行 [s]"), Description("この時間は積分分の角速度だけで動かし続け、過ぎたら rate 0 で待つ。")]
        public double CoastSec { get; set; } = 0.5;
        [Category("3 モード切替"), DisplayName("積分を捨てるまでの待ち [s]"),
         Description("待機（rate 0）に入ってからこの時間で積分を捨てる。0 ですぐ捨てる（捕捉し直したときに古い積分で押さないように）。")]
        public double HoldResetSec { get; set; } = 0;
        [Category("3 モード切替"), DisplayName("結果の有効期限 [ms]"), Description("これより古い検出結果は見失いとして扱う。")]
        public double StaleMs { get; set; } = 500;
        [Category("3 モード切替"), DisplayName("積分の上限 [deg/s]"),
         Description("積分は追尾ソフトの小さなずれを補う分。大きな動きは追尾ソフトに任せるので小さくする（大きいと見失ったときや天頂の後に行き過ぎる）。")]
        public double IntegralMaxRate { get; set; } = 0.05;
        [Category("3 モード切替"), DisplayName("追いつけないときは積分を止める"),
         Description("指令を出しているのに誤差が 1 秒で増えている軸（架台が速さの上限で追いつけない）は、積分を進めない。")]
        public bool FreezeIntegralWhenLagging { get; set; } = true;
        [Category("4 高度補正"), DisplayName("この高度より上は方位の積分を止める [deg]"),
         Description("天頂付近は方位軸が追いつけないので、方位（軸 0）の積分を進めない。90 で使わない。")]
        public double HighAltDeg { get; set; } = 80;

        /// <summary>設定の版。古い版の保存値は、既定値のままの項目だけ新しい既定値にする（FromText）。</summary>
        [Browsable(false)] public int ParamsVersion { get; set; } = CurrentVersion;
        public const int CurrentVersion = 2;
        [Category("3 モード切替"), DisplayName("手動後の再開待ち [s]")] public double ManualResumeSec { get; set; } = 1.0;
        [Category("3 モード切替"), DisplayName("通信途絶とみなす連続失敗数")] public int MaxCommFailures { get; set; } = 3;

        // 高度補正（FR-G4）
        [Category("4 高度補正"), DisplayName("経緯台（方位軸を高度で補正）")] public bool AltAzMount { get; set; } = true;
        [Category("4 高度補正"), DisplayName("高度の取得周期 [s]")] public double AltPollSec { get; set; } = 2;
        [Category("4 高度補正"), DisplayName("cos(高度) の下限"), Description("天頂付近でゲインが際限なく上がらないようにする（0.4 で最大 2.5 倍）。")]
        public double MinCosAlt { get; set; } = 0.4;

        // キャリブレーション（FR-G2）
        [Category("5 キャリブレーション"), DisplayName("ガイド: 角速度 [deg/s]")] public double CalGuideRate { get; set; } = 0.05;
        [Category("5 キャリブレーション"), DisplayName("ガイド: 時間 [s]")] public double CalGuideSec { get; set; } = 2;
        [Category("5 キャリブレーション"), DisplayName("メイン: 角速度 [deg/s]")] public double CalMainRate { get; set; } = 0.005;
        [Category("5 キャリブレーション"), DisplayName("メイン: 時間 [s]")] public double CalMainSec { get; set; } = 2;
        [Category("5 キャリブレーション"), DisplayName("止めた後の待ち [s]")] public double CalSettleSec { get; set; } = 0.7;
        [Category("5 キャリブレーション"), DisplayName("位置の平均時間 [s]")] public double CalMeasureSec { get; set; } = 0.5;

        public ControllerParams Clone() { return (ControllerParams)MemberwiseClone(); }

        public string ToText()
        {
            var sb = new StringBuilder();
            foreach (var pi in GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(pi.Name).Append('=').Append(Convert.ToString(pi.GetValue(this), CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static ControllerParams FromText(string text)
        {
            var p = new ControllerParams();
            if (string.IsNullOrEmpty(text)) return p;
            p.ParamsVersion = 1; // 版の無い保存値は版 1（v1.1.0 まで）
            foreach (var kv in text.Split(','))
            {
                int i = kv.IndexOf('=');
                if (i <= 0) continue;
                var pi = typeof(ControllerParams).GetProperty(kv.Substring(0, i).Trim());
                if (pi == null || !pi.CanWrite) continue;
                try { pi.SetValue(p, Convert.ChangeType(kv.Substring(i + 1).Trim(), pi.PropertyType, CultureInfo.InvariantCulture)); }
                catch (FormatException) { }
            }
            if (p.ParamsVersion < 2)
            {
                // 版 1 の既定値のままなら、版 2 の既定値にする（利用者が変えた値はそのまま）
                if (p.FineEnterFrames == 5) p.FineEnterFrames = 2;
                if (p.IntegralMaxRate == 0.5) p.IntegralMaxRate = 0.05;
                if (p.HoldResetSec == 5) p.HoldResetSec = 0;
                if (p.MinCosAlt == 0.2) p.MinCosAlt = 0.4;
            }
            p.ParamsVersion = CurrentVersion;
            return p;
        }
    }

    /// <summary>UI に見せる状態。</summary>
    public struct ControllerStatus
    {
        public AcMode Mode;
        public bool Enabled;
        public string Reason;
        public bool GuideOk, MainOk;
        public double GuideEx, GuideEy, MainEx, MainEy;
        public double Cmd0, Cmd1, Int0, Int1;
        public double AltDeg, Col0Scale;
        public double RttMs;
        public int CommFailures;
        public int MainOkRun;
        // 校正の有無に関係なく、最後に受け取った検出結果（表示用）
        public string GuideDet, MainDet;
        public bool GuideRawHas, MainRawHas;
        public double GuideRawEx, GuideRawEy, MainRawEx, MainRawEy;
        public string CalProgress;
        public long Updates;
    }

    public sealed class GuideController : IDisposable
    {
        private struct Sample
        {
            public bool Has;
            public GcDetection D;
            public bool HasTarget;
            public double Tx, Ty;
            public long Ticks; // 受け取った時刻
        }

        private readonly object sync = new object();
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private Sample guide, main;
        private int mainOkRun;
        private IMountCorrector mount;
        private ControllerParams prm = new ControllerParams();
        private Calibration calGuide, calMain;

        private Thread thread;
        private volatile bool run;
        private volatile bool enabled;
        private volatile bool calibrating;
        private volatile bool abortCal;
        private AcMode mode = AcMode.Off;
        private string reason = "";
        private string calProgress = "";

        // 制御の内部状態（制御スレッドだけが触る。表示用は status にコピー）
        private double int0, int1;
        private double lastUpdateSec = double.NaN, lastSendSec = double.NegativeInfinity;
        private long lastGuideFrame = -1, lastMainFrame = -1;
        private double lastActiveOkSec, holdSinceSec = double.NaN, mainLostSinceSec = double.NaN;
        private double altDeg = double.NaN, lastAltPollSec = double.NegativeInfinity;
        private ControllerStatus status;
        private long updates;

        private StreamWriter log;
        private string logPath;

        public event Action<string> Message;

        public GuideController()
        {
            DetectionBus.Published += OnDetection;
            ManualOverride.Began += OnManualBegan;
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        }

        // ---------------------------------------------------------------- 設定

        public IMountCorrector Mount
        {
            get { return mount; }
            set
            {
                if (enabled || calibrating) throw new InvalidOperationException("自動補正・校正中は出力先を変えられません");
                mount = value;
            }
        }

        public ControllerParams Params
        {
            get { lock (sync) return prm.Clone(); }
            set { lock (sync) prm = value.Clone(); }
        }

        public Calibration GuideCalibration { get { return calGuide; } set { calGuide = value; } }
        public Calibration MainCalibration { get { return calMain; } set { calMain = value; } }
        public bool Enabled { get { return enabled; } }
        public bool Calibrating { get { return calibrating; } }
        public string LogPath { get { return logPath; } }

        public ControllerStatus GetStatus()
        {
            lock (sync)
            {
                var s = status;
                s.Enabled = enabled;
                s.Mode = calibrating ? AcMode.Calibrating : mode;
                s.Reason = reason;
                s.CalProgress = calProgress;
                s.MainOkRun = mainOkRun;
                if (mount != null) { s.RttMs = mount.LastRttMs; s.CommFailures = mount.ConsecutiveFailures; }
                RawDetection(guide, out s.GuideDet, out s.GuideRawHas, out s.GuideRawEx, out s.GuideRawEy);
                RawDetection(main, out s.MainDet, out s.MainRawHas, out s.MainRawEx, out s.MainRawEy);
                return s;
            }
        }

        private static void RawDetection(Sample smp, out string det, out bool has, out double ex, out double ey)
        {
            has = false; ex = ey = 0;
            if (!smp.Has) { det = "受信なし"; return; }
            if ((Stopwatch.GetTimestamp() - smp.Ticks) * 1000.0 / Stopwatch.Frequency > 1000) { det = "途絶"; return; }
            switch (smp.D.Status)
            {
                case GcDetStatus.Ok: det = "検出"; break;
                case GcDetStatus.Low: det = "低信頼"; break;
                default: det = "未検出"; return;
            }
            if (!smp.HasTarget) { det += "(目標なし)"; return; }
            has = true;
            ex = smp.D.fullX - smp.Tx;
            ey = smp.D.fullY - smp.Ty;
        }

        // ---------------------------------------------------------------- 検出結果の受け取り（検出スレッド）

        private void OnDetection(VideoRole role, GcDetection d, bool hasTarget, double tx, double ty)
        {
            var s = new Sample { Has = true, D = d, HasTarget = hasTarget, Tx = tx, Ty = ty, Ticks = Stopwatch.GetTimestamp() };
            bool active;
            lock (sync)
            {
                if (role == VideoRole.Guide) guide = s;
                else
                {
                    main = s;
                    mainOkRun = d.Status == GcDetStatus.Ok ? mainOkRun + 1 : 0;
                }
                active = mode == AcMode.Fine ? role == VideoRole.Main : true;
            }
            if (active) wake.Set();
        }

        private bool Usable(Sample s, Calibration cal, double maxErrPx, double staleMs, out double ex, out double ey)
        {
            ex = ey = 0;
            if (!s.Has || !s.HasTarget || cal == null || !cal.Valid) return false;
            if (s.D.Status != GcDetStatus.Ok) return false;
            if ((Stopwatch.GetTimestamp() - s.Ticks) * 1000.0 / Stopwatch.Frequency > staleMs) return false;
            ex = s.D.fullX - s.Tx;
            ey = s.D.fullY - s.Ty;
            return Math.Sqrt(ex * ex + ey * ey) <= maxErrPx;
        }

        // ---------------------------------------------------------------- ON / OFF（FR-G5）

        public void Enable()
        {
            if (enabled) return;
            if (calibrating) throw new InvalidOperationException("校正中です");
            if (mount == null || !mount.IsConnected) throw new InvalidOperationException("架台に接続していません");
            if (calGuide == null || !calGuide.Valid) throw new InvalidOperationException("ガイドの校正がありません");
            lock (sync)
            {
                int0 = int1 = 0;
                lastUpdateSec = double.NaN;
                lastSendSec = double.NegativeInfinity;
                holdSinceSec = mainLostSinceSec = double.NaN;
                lastActiveOkSec = Now;
                mode = AcMode.Acquire;
                reason = "開始";
            }
            enabled = true;
            run = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "GuideController", Priority = ThreadPriority.AboveNormal };
            thread.Start();
            Log("enable", "");
        }

        /// <summary>自動補正を止め、動かした軸に rate 0 を送る。</summary>
        public void Disable(string why)
        {
            bool was = enabled;
            enabled = false;
            run = false;
            if (thread != null && thread != Thread.CurrentThread) { wake.Set(); thread.Join(2000); }
            thread = null;
            bool stopped = SafeStop();
            lock (sync) { mode = AcMode.Off; reason = why + (stopped ? "" : "（停止を確認できません）"); }
            if (was) Log("disable", why);
            if (!stopped) Notify("rate 0 の応答を確認できません。SynScan Pro 側で停止を確認してください");
        }

        private bool SafeStop()
        {
            var m = mount;
            if (m == null) return true;
            try { return m.StopMovedAxes(); }
            catch (Exception ex) { Notify("停止の送信に失敗: " + ex.Message); return false; }
        }

        private void OnManualBegan()
        {
            // UI スレッドから同期的に呼ばれる。手動の指令より先に、自動補正の rate を 0 にする
            if (!enabled) return;
            SafeStop();
            lock (sync) { mode = AcMode.Manual; reason = "手動操作中"; }
            Log("manual", "");
        }

        private void OnProcessExit(object sender, EventArgs e)
        {
            enabled = false; run = false; abortCal = true;
            SafeStop();
        }

        private double Now { get { return clock.Elapsed.TotalSeconds; } }

        // ---------------------------------------------------------------- 制御ループ

        private void Loop()
        {
            try
            {
                while (run)
                {
                    wake.WaitOne(20);
                    if (!run) break;
                    Step();
                }
            }
            catch (Exception ex)
            {
                // 例外時も必ず止める（FR-G7）
                enabled = false; run = false;
                SafeStop();
                lock (sync) { mode = AcMode.Fault; reason = "例外: " + ex.Message; }
                Log("fault", ex.Message);
                Notify("自動補正を止めました（例外）: " + ex.Message);
            }
        }

        private void Fault(string why)
        {
            enabled = false; run = false;
            SafeStop();
            lock (sync) { mode = AcMode.Fault; reason = why; }
            Log("fault", why);
            Notify("自動補正を止めました: " + why);
        }

        private void Step()
        {
            var p = Params;
            var m = mount;
            double now = Now;
            if (m == null || !m.IsConnected || m.ConsecutiveFailures >= p.MaxCommFailures)
            {
                Fault("通信途絶" + (m != null && !string.IsNullOrEmpty(m.LastError) ? "（" + m.LastError + "）" : ""));
                return;
            }

            // 手動操作中・直後は何も送らない（停止は OnManualBegan で送った）
            if (ManualOverride.IsActive || ManualOverride.SecondsSinceEnd < p.ManualResumeSec)
            {
                lock (sync) { if (mode != AcMode.Manual) { mode = AcMode.Manual; reason = "手動操作中"; } }
                lastUpdateSec = double.NaN;
                return;
            }

            // 高度（FR-G4）
            if (p.AltAzMount && now - lastAltPollSec >= p.AltPollSec)
            {
                lastAltPollSec = now;
                double az, alt;
                if (m.TryGetAltAz(out az, out alt)) altDeg = alt;
            }

            Sample g, mn;
            int okRun;
            AcMode cur;
            lock (sync) { g = guide; mn = main; okRun = mainOkRun; cur = mode; }
            string why = null;
            if (cur == AcMode.Manual)
            {
                cur = AcMode.Acquire; why = "手動操作の後に再開";
                lastActiveOkSec = now; holdSinceSec = mainLostSinceSec = double.NaN;
            }

            double gex, gey, mex, mey;
            bool gOk = Usable(g, calGuide, p.GuideMaxErrorPx, p.StaleMs, out gex, out gey);
            bool mOk = Usable(mn, calMain, p.MainMaxErrorPx, p.StaleMs, out mex, out mey);

            // ---- モード切替（ヒステリシス付き）
            if (cur == AcMode.Fine)
            {
                if (mOk) mainLostSinceSec = double.NaN;
                else
                {
                    if (double.IsNaN(mainLostSinceSec)) mainLostSinceSec = now;
                    if (now - mainLostSinceSec >= p.FineExitSec) { cur = gOk ? AcMode.Acquire : AcMode.Hold; why = "メインで見失い"; }
                }
            }
            else if (mOk && okRun >= p.FineEnterFrames)
            {
                cur = AcMode.Fine; why = "メインで連続検出"; mainLostSinceSec = double.NaN;
            }
            else if (cur == AcMode.Hold && gOk)
            {
                cur = AcMode.Acquire; why = "ガイドで再検出";
            }

            bool activeOk = cur == AcMode.Fine ? mOk : gOk;
            bool isFine = cur == AcMode.Fine;
            if (activeOk) { lastActiveOkSec = now; holdSinceSec = double.NaN; }
            else if (cur != AcMode.Hold && now - lastActiveOkSec > p.CoastSec)
            {
                cur = AcMode.Hold; why = "見失い";
            }

            if (why != null) SetMode(cur, why);
            if (p.AutoGuideAim) LearnGuideAim(gOk, mOk, g.D.frameNo, gex, gey, mex, mey, Math.Max(50, p.MainMaxErrorPx / 4));

            // ---- 指令
            double periodMs = isFine ? p.MainPeriodMs : p.GuidePeriodMs;
            if (cur == AcMode.Hold)
            {
                if (double.IsNaN(holdSinceSec))
                {
                    holdSinceSec = now;
                    Send(m, 0, 0, now, "hold");
                }
                else if (now - holdSinceSec > p.HoldResetSec && (int0 != 0 || int1 != 0))
                {
                    int0 = int1 = 0;
                    Log("hold", "積分を捨てる");
                }
                lastUpdateSec = double.NaN;
                return;
            }

            if (!activeOk)
            {
                // 惰行: 積分分（ISS のずれの速さの推定）だけで動かし続ける
                if (now - lastSendSec >= periodMs / 1000.0) Send(m, int0, int1, now, "coast");
                lastUpdateSec = double.NaN;
                return;
            }

            long frame = isFine ? mn.D.frameNo : g.D.frameNo;
            long lastFrame = isFine ? lastMainFrame : lastGuideFrame;
            if (frame == lastFrame) return;              // 新しい結果がない
            if (now - lastSendSec < periodMs / 1000.0 * 0.9) return; // 送信周期
            if (isFine) lastMainFrame = frame; else lastGuideFrame = frame;

            var cal = isFine ? calMain : calGuide;
            double ex = isFine ? mex : gex, ey = isFine ? mey : gey;
            double col0 = 1;
            if (p.AltAzMount && !double.IsNaN(altDeg) && !double.IsNaN(cal.AltDeg))
            {
                double c = Math.Max(p.MinCosAlt, Math.Cos(altDeg * Math.PI / 180));
                double c0 = Math.Max(p.MinCosAlt, Math.Cos(cal.AltDeg * Math.PI / 180));
                col0 = c / c0;
            }
            double a0, a1;
            if (!cal.ToAngles(ex, ey, col0, out a0, out a1)) { Fault("校正の行列が不正"); return; }
            // 画像の誤差を 0 にするには、架台を −a だけ動かす
            double e0 = -a0, e1 = -a1;

            double kp = isFine ? p.MainKp : p.GuideKp, ki = isFine ? p.MainKi : p.GuideKi;
            double dead = isFine ? p.MainDeadbandPx : p.GuideDeadbandPx;
            double maxRate = isFine ? p.MainMaxRate : p.GuideMaxRate;
            // 捕捉中でもメインに見え始めたら減速する（精密へ切り替わる前に画角を通り過ぎないように）
            bool approach = !isFine && mOk && p.ApproachMaxRate > 0 && p.ApproachMaxRate < maxRate;
            if (approach) maxRate = p.ApproachMaxRate;
            double dt = double.IsNaN(lastUpdateSec) ? periodMs / 1000.0 : Math.Min(now - lastUpdateSec, 3 * periodMs / 1000.0);
            lastUpdateSec = now;

            bool inDead = Math.Sqrt(ex * ex + ey * ey) < dead;
            if (inDead) { e0 = 0; e1 = 0; }
            // 架台が追いつけていない軸（指令の向きに誤差が 1 秒で増えている）と、天頂付近の方位は積分を進めない。
            // 進めると、追尾が追いついた後に溜まった積分で押し続けて行き過ぎる
            bool lag0, lag1;
            UpdateLagging(now, e0, e1, out lag0, out lag1);
            if (!p.FreezeIntegralWhenLagging) lag0 = lag1 = false;
            if (p.AltAzMount && !double.IsNaN(altDeg) && altDeg >= p.HighAltDeg) lag0 = true;
            double n0 = lag0 ? int0 : Clamp(int0 + ki * e0 * dt, p.IntegralMaxRate);
            double n1 = lag1 ? int1 : Clamp(int1 + ki * e1 * dt, p.IntegralMaxRate);
            double c0r = kp * e0 + n0, c1r = kp * e1 + n1;
            // 飽和しているときは積分を進めない（ワインドアップ防止）
            if (Math.Abs(c0r) <= maxRate || Math.Sign(e0) != Math.Sign(c0r)) int0 = n0;
            if (Math.Abs(c1r) <= maxRate || Math.Sign(e1) != Math.Sign(c1r)) int1 = n1;
            c0r = Clamp(kp * e0 + int0, maxRate);
            c1r = Clamp(kp * e1 + int1, maxRate);

            lock (sync)
            {
                status.GuideOk = gOk; status.MainOk = mOk;
                status.GuideEx = gex; status.GuideEy = gey; status.MainEx = mex; status.MainEy = mey;
                status.Int0 = int0; status.Int1 = int1;
                status.AltDeg = altDeg; status.Col0Scale = col0;
                status.Updates = ++updates;
            }
            string tag = (isFine ? "fine" : approach ? "approach" : "acquire") + (lag0 ? "+lag0" : "") + (lag1 ? "+lag1" : "");
            Send(m, c0r, c1r, now, tag, g, mn, gex, gey, mex, mey, a0, a1, col0);
        }

        // ---------------------------------------------------------------- 追いつけていない軸の判定

        // 1 秒前の誤差（架台の角度、deg。「動かすべき量」なので、指令と同じ符号なら指令の向きに誤差が残っている）
        private double lagSnapSec = double.NaN, lagSnap0, lagSnap1;
        private bool lagging0, lagging1;
        private const double LagWindowSec = 1.0;
        private const double LagGrowDeg = 0.002;   // これ以上増えたら「追いつけていない」

        /// <summary>
        /// 1 秒ごとに、各軸の誤差が前回より増えていて、その向きに指令を出し続けているかを見る。
        /// 指令しているのに誤差が増える = 架台が上限で回っていて、補正が効いていない。
        /// </summary>
        private void UpdateLagging(double now, double e0, double e1, out bool lag0, out bool lag1)
        {
            if (double.IsNaN(lagSnapSec) || now - lagSnapSec > 3 * LagWindowSec)
            {
                lagSnapSec = now; lagSnap0 = e0; lagSnap1 = e1; lagging0 = lagging1 = false;
            }
            else if (now - lagSnapSec >= LagWindowSec)
            {
                var m = mount;
                double r0 = m != null ? m.LastRate(0) : 0, r1 = m != null ? m.LastRate(1) : 0;
                lagging0 = Math.Abs(e0) > Math.Abs(lagSnap0) + LagGrowDeg && Math.Sign(e0) == Math.Sign(lagSnap0) && Math.Sign(r0) == Math.Sign(e0) && r0 != 0;
                lagging1 = Math.Abs(e1) > Math.Abs(lagSnap1) + LagGrowDeg && Math.Sign(e1) == Math.Sign(lagSnap1) && Math.Sign(r1) == Math.Sign(e1) && r1 != 0;
                lagSnapSec = now; lagSnap0 = e0; lagSnap1 = e1;
            }
            lag0 = lagging0; lag1 = lagging1;
        }

        // ---------------------------------------------------------------- ガイドの照準の自動合わせ

        // 精密でメインの中心に合っている間の、ガイドでの誤差（目標の位置 - 照準点、全画面 px）の合計
        private double aimSumX, aimSumY;
        private int aimN;
        private long aimLastFrame = -1;
        private double aimShiftX, aimShiftY;   // sync
        private bool aimShiftPending;          // sync
        private const int AimSamples = 15;

        /// <summary>
        /// ガイドとメインの両方で目標が見えている間（捕捉でも精密でも）、「メインの中心がガイドのどこに来るか」を求めて平均し、
        /// ガイドの照準点からずれていれば、そのずれを「照準点を動かす量」として渡す（UI スレッドが TakeGuideAimShift で受け取る）。
        /// メインの中心 = ガイドでの位置 − (メインの誤差をガイドの画素に直したもの)。メインの誤差が大きいほど校正の誤差が効くので、
        /// tolPx（メインの画素）以内のときだけ使う。
        /// </summary>
        private void LearnGuideAim(bool gOk, bool mOk, long guideFrame, double gex, double gey, double mex, double mey, double tolPx)
        {
            double dx, dy;
            if (!gOk || !mOk || Math.Sqrt(mex * mex + mey * mey) > tolPx || !MainCenterOffsetInGuide(gex, gey, mex, mey, out dx, out dy))
            { aimN = 0; aimSumX = aimSumY = 0; return; }
            if (guideFrame == aimLastFrame) return; // ガイドの新しいフレームごとに 1 回
            aimLastFrame = guideFrame;
            aimSumX += dx; aimSumY += dy; aimN++;
            if (aimN < AimSamples) return;
            dx = aimSumX / aimN; dy = aimSumY / aimN;
            aimN = 0; aimSumX = aimSumY = 0;
            QueueGuideAimShift(dx, dy);
        }

        private void QueueGuideAimShift(double dx, double dy)
        {
            if (Math.Sqrt(dx * dx + dy * dy) < 1.0) return; // 1 px 未満は動かさない
            lock (sync) { aimShiftX = dx; aimShiftY = dy; aimShiftPending = true; }
            Log("guide_aim", string.Format(CultureInfo.InvariantCulture, "ガイドの照準を {0:+0.0;-0.0}, {1:+0.0;-0.0} px 動かす", dx, dy));
        }

        /// <summary>
        /// ガイドの照準点から見た、メインの中心の位置（ガイドの全画面 px）。ガイドの誤差 (gex, gey) とメインの誤差 (mex, mey) は
        /// 同じ目標の「位置 − 目標点」。メインの誤差を架台の角度に直し、それをガイドの画素に直して引く。
        /// </summary>
        private bool MainCenterOffsetInGuide(double gex, double gey, double mex, double mey, out double dx, out double dy)
        {
            dx = dy = 0;
            var cg = calGuide; var cm = calMain;
            if (cg == null || cm == null || !cg.Valid || !cm.Valid) return false;
            double colM = AltCol0(cm), colG = AltCol0(cg);
            double a0, a1;
            if (!cm.ToAngles(mex, mey, colM, out a0, out a1)) return false;
            // ガイドの画素 = J（軸 0 の列は高度補正）× 角度
            double px = cg.J00 * colG * a0 + cg.J01 * a1;
            double py = cg.J10 * colG * a0 + cg.J11 * a1;
            dx = gex - px; dy = gey - py;
            return true;
        }

        /// <summary>高度補正の倍率（軸 0 の列に掛ける）。Step と同じ計算。</summary>
        private double AltCol0(Calibration cal)
        {
            var p = Params;
            if (!p.AltAzMount || double.IsNaN(altDeg) || double.IsNaN(cal.AltDeg)) return 1;
            double c = Math.Max(p.MinCosAlt, Math.Cos(altDeg * Math.PI / 180));
            double c0 = Math.Max(p.MinCosAlt, Math.Cos(cal.AltDeg * Math.PI / 180));
            return c / c0;
        }

        /// <summary>メインの校正が終わったとき: 両方で目標が見えていれば、すぐにガイドの照準点をメインの中心に合わせる。</summary>
        private void LearnGuideAimAfterCalibration()
        {
            if (!Params.AutoGuideAim) return;
            Sample g, mn;
            lock (sync) { g = guide; mn = main; }
            double gex, gey, mex, mey, dx, dy;
            var p = Params;
            if (!Usable(g, calGuide, p.GuideMaxErrorPx, p.StaleMs, out gex, out gey)) return;
            if (!Usable(mn, calMain, p.MainMaxErrorPx, p.StaleMs, out mex, out mey)) return;
            if (!MainCenterOffsetInGuide(gex, gey, mex, mey, out dx, out dy)) return;
            QueueGuideAimShift(dx, dy);
        }

        /// <summary>ガイドの照準点を動かす量（全画面 px）があれば取り出す（UI スレッド）。</summary>
        public bool TakeGuideAimShift(out double dx, out double dy)
        {
            lock (sync)
            {
                dx = aimShiftX; dy = aimShiftY;
                bool r = aimShiftPending;
                aimShiftPending = false;
                return r;
            }
        }

        private void SetMode(AcMode m, string why)
        {
            lock (sync) { mode = m; reason = why; }
            Log("mode", m + " " + why);
        }

        private void Send(IMountCorrector m, double r0, double r1, double now, string tag,
            Sample g = default(Sample), Sample mn = default(Sample),
            double gex = double.NaN, double gey = double.NaN, double mex = double.NaN, double mey = double.NaN,
            double a0 = double.NaN, double a1 = double.NaN, double col0 = double.NaN)
        {
            // 値が変わらない軸は送らない（MoveAxis は次の指令まで保持される）
            bool ok = true;
            bool s0 = Math.Abs(m.LastRate(0) - r0) > 1e-7, s1 = Math.Abs(m.LastRate(1) - r1) > 1e-7;
            if (s0) ok &= m.SetRate(0, r0);
            if (s1) ok &= m.SetRate(1, r1);
            lastSendSec = now;
            lock (sync) { status.Cmd0 = r0; status.Cmd1 = r1; }
            WriteRow(tag, g, mn, gex, gey, mex, mey, a0, a1, r0, r1, s0 || s1, ok, col0);
        }

        private static double Clamp(double v, double lim) { return Math.Max(-lim, Math.Min(lim, v)); }

        // ---------------------------------------------------------------- キャリブレーション（FR-G2）

        public bool StartCalibration(VideoRole role)
        {
            if (enabled) throw new InvalidOperationException("自動補正を止めてから校正してください");
            if (calibrating) return false;
            if (mount == null || !mount.IsConnected) throw new InvalidOperationException("架台に接続していません");
            calibrating = true;
            abortCal = false;
            var t = new Thread(() => CalibrateThread(role)) { IsBackground = true, Name = "Calibration" };
            t.Start();
            return true;
        }

        public void AbortCalibration() { abortCal = true; }

        private void CalibrateThread(VideoRole role)
        {
            string name = role == VideoRole.Guide ? "ガイド" : "メイン";
            try
            {
                var p = Params;
                double rate = role == VideoRole.Guide ? p.CalGuideRate : p.CalMainRate;
                double sec = role == VideoRole.Guide ? p.CalGuideSec : p.CalMainSec;
                var m = mount;
                double az, alt = double.NaN;
                if (!m.TryGetAltAz(out az, out alt)) alt = double.NaN;
                var col = new double[2, 2];
                for (int axis = 0; axis < 2; axis++)
                {
                    Progress(string.Format("{0} 軸 {1}: 開始位置", name, axis));
                    double x0, y0, x1, y1, x2, y2;
                    Settle(p.CalSettleSec);
                    MeasureOrThrow(role, p.CalMeasureSec, out x0, out y0);
                    Progress(string.Format("{0} 軸 {1}: +{2} deg/s × {3} s", name, axis, rate, sec));
                    double tPlus = Pulse(m, axis, rate, sec);
                    Settle(p.CalSettleSec);
                    MeasureOrThrow(role, p.CalMeasureSec, out x1, out y1);
                    Progress(string.Format("{0} 軸 {1}: −{2} deg/s × {3} s（戻す）", name, axis, rate, sec));
                    double tMinus = Pulse(m, axis, -rate, sec);
                    Settle(p.CalSettleSec);
                    MeasureOrThrow(role, p.CalMeasureSec, out x2, out y2);
                    // 往路と復路の差を取ると、校正中の一定のずれ（ISS の動きなど）が打ち消される
                    double amount = rate * (tPlus + tMinus) / 2;
                    col[0, axis] = ((x1 - x0) - (x2 - x1)) / 2 / amount;
                    col[1, axis] = ((y1 - y0) - (y2 - y1)) / 2 / amount;
                    Log("cal", string.Format(CultureInfo.InvariantCulture,
                        "{0} axis{1} p0=({2:0.0},{3:0.0}) p1=({4:0.0},{5:0.0}) p2=({6:0.0},{7:0.0}) t+={8:0.000} t-={9:0.000}",
                        name, axis, x0, y0, x1, y1, x2, y2, tPlus, tMinus));
                }
                // 校正中に高度が変わる（ISS 追尾中など）ので、開始と終了の平均を校正時の高度とする
                double az2, alt2;
                if (!double.IsNaN(alt) && m.TryGetAltAz(out az2, out alt2)) alt = (alt + alt2) / 2;
                var c = new Calibration
                {
                    J00 = col[0, 0], J01 = col[0, 1], J10 = col[1, 0], J11 = col[1, 1],
                    AltDeg = alt, TimeUtc = DateTime.UtcNow,
                };
                if (!c.Valid) throw new InvalidOperationException("行列が特異です（像が動いていません）");
                string warn = "";
                double ratio = c.Scale0 / Math.Max(1e-9, c.Scale1);
                if (Math.Abs(c.Orthogonality - 90) > 30) warn += string.Format("  注意: 2 軸のなす角が {0:0}°", c.Orthogonality);
                if (!p.AltAzMount && (ratio < 0.5 || ratio > 2)) warn += string.Format("  注意: 2 軸の倍率比 {0:0.00}", ratio);
                c.Note = warn;
                if (role == VideoRole.Guide) calGuide = c; else calMain = c;
                Progress(name + " 校正完了: " + c.Describe() + warn);
                Log("cal", name + " done " + c.ToText());
                Notify(name + "の校正が終わりました。\r\n" + c.Describe() + warn);
                if (role == VideoRole.Main) LearnGuideAimAfterCalibration();
            }
            catch (Exception ex)
            {
                Progress(name + " 校正失敗: " + ex.Message);
                Log("cal", name + " failed " + ex.Message);
                Notify(name + "の校正に失敗しました: " + ex.Message);
            }
            finally
            {
                SafeStop();
                calibrating = false;
            }
        }

        private void Progress(string s) { lock (sync) calProgress = s; }

        private void CheckAbort()
        {
            if (abortCal) throw new OperationCanceledException("中止しました");
            if (ManualOverride.IsActive) throw new OperationCanceledException("手動操作があったため中止しました");
        }

        private void Settle(double sec)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < sec) { CheckAbort(); Thread.Sleep(10); }
        }

        /// <summary>rate で sec 秒動かして止める。実際に動かした時間（送信の間隔）を返す。</summary>
        private double Pulse(IMountCorrector m, int axis, double rate, double sec)
        {
            CheckAbort();
            long t0 = Stopwatch.GetTimestamp();
            if (!m.SetRate(axis, rate)) { m.StopMovedAxes(); throw new InvalidOperationException("MoveAxis の応答がありません"); }
            try
            {
                while ((Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency < sec - 0.015) { CheckAbort(); Thread.Sleep(5); }
                while ((Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency < sec) Thread.SpinWait(100);
            }
            finally
            {
                m.SetRate(axis, 0);
            }
            return (Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency;
        }

        private void MeasureOrThrow(VideoRole role, double sec, out double x, out double y)
        {
            double sx = 0, sy = 0;
            int n = 0;
            long last = -1;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < sec || (n < 3 && sw.Elapsed.TotalSeconds < sec + 2))
            {
                CheckAbort();
                Sample s;
                lock (sync) s = role == VideoRole.Guide ? guide : main;
                if (s.Has && s.D.frameNo != last && s.D.Status == GcDetStatus.Ok)
                {
                    last = s.D.frameNo;
                    sx += s.D.fullX; sy += s.D.fullY; n++;
                }
                Thread.Sleep(5);
            }
            if (n < 3) throw new InvalidOperationException((role == VideoRole.Guide ? "ガイド" : "メイン") + "で ISS（目標）を検出できません");
            x = sx / n; y = sy / n;
        }

        // ---------------------------------------------------------------- ログ（CSV）

        public const string CsvHeader =
            "t_s,utc,event,mode,detail,g_status,g_x,g_y,g_ex,g_ey,m_status,m_x,m_y,m_ex,m_ey," +
            "a0_deg,a1_deg,cmd0_dps,cmd1_dps,int0_dps,int1_dps,sent,ack,alt_deg,col0_scale,rtt_ms,comm_fail";

        public void StartLog(string path)
        {
            StopLog();
            var w = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = false };
            w.WriteLine("# SynScanControl auto-centering log  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            w.WriteLine("# params " + Params.ToText());
            w.WriteLine("# cal_guide " + (calGuide != null ? calGuide.ToText() : "none"));
            w.WriteLine("# cal_main " + (calMain != null ? calMain.ToText() : "none"));
            w.WriteLine(CsvHeader);
            lock (sync) { log = w; logPath = path; }
        }

        public void StopLog()
        {
            lock (sync)
            {
                if (log != null) { try { log.Dispose(); } catch { } }
                log = null; logPath = null;
            }
        }

        private void Log(string ev, string detail)
        {
            WriteLine(ev, detail, default(Sample), default(Sample), double.NaN, double.NaN, double.NaN, double.NaN,
                double.NaN, double.NaN, double.NaN, double.NaN, false, true, double.NaN);
        }

        private void WriteRow(string tag, Sample g, Sample mn, double gex, double gey, double mex, double mey,
            double a0, double a1, double r0, double r1, bool sent, bool ack, double col0)
        {
            WriteLine("cmd", tag, g, mn, gex, gey, mex, mey, a0, a1, r0, r1, sent, ack, col0);
        }

        private void WriteLine(string ev, string detail, Sample g, Sample mn, double gex, double gey, double mex, double mey,
            double a0, double a1, double r0, double r1, bool sent, bool ack, double col0)
        {
            lock (sync)
            {
                if (log == null) return;
                var inv = CultureInfo.InvariantCulture;
                var sb = new StringBuilder(256);
                sb.Append(Now.ToString("0.000", inv)).Append(',');
                sb.Append(DateTime.UtcNow.ToString("HH:mm:ss.fff", inv)).Append(',');
                sb.Append(ev).Append(',').Append(mode).Append(',').Append((detail ?? "").Replace(',', ';')).Append(',');
                AppendDet(sb, g, gex, gey);
                AppendDet(sb, mn, mex, mey);
                sb.Append(F(a0)).Append(',').Append(F(a1)).Append(',').Append(F(r0)).Append(',').Append(F(r1)).Append(',');
                sb.Append(F(int0)).Append(',').Append(F(int1)).Append(',');
                sb.Append(sent ? 1 : 0).Append(',').Append(ack ? 1 : 0).Append(',');
                sb.Append(F(altDeg, "0.00")).Append(',').Append(F(col0, "0.000")).Append(',');
                var m = mount;
                sb.Append(m != null ? m.LastRttMs.ToString("0.0", inv) : "").Append(',');
                sb.Append(m != null ? m.ConsecutiveFailures.ToString(inv) : "");
                try { log.WriteLine(sb.ToString()); }
                catch (IOException) { try { log.Dispose(); } catch { } log = null; }
            }
        }

        private static void AppendDet(StringBuilder sb, Sample s, double ex, double ey)
        {
            if (!s.Has) { sb.Append(",,,,,"); return; }
            var inv = CultureInfo.InvariantCulture;
            sb.Append((int)s.D.Status).Append(',')
              .Append(s.D.fullX.ToString("0.00", inv)).Append(',').Append(s.D.fullY.ToString("0.00", inv)).Append(',')
              .Append(F(ex, "0.00")).Append(',').Append(F(ey, "0.00")).Append(',');
        }

        private static string F(double v, string fmt = "0.000000")
        {
            return double.IsNaN(v) ? "" : v.ToString(fmt, CultureInfo.InvariantCulture);
        }

        private void Notify(string s)
        {
            var h = Message;
            if (h != null) { try { h(s); } catch { } }
        }

        public void FlushLog()
        {
            lock (sync) { if (log != null) { try { log.Flush(); } catch { } } }
        }

        public void Dispose()
        {
            abortCal = true;
            Disable("終了");
            DetectionBus.Published -= OnDetection;
            ManualOverride.Began -= OnManualBegan;
            AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
            StopLog();
        }
    }
}
