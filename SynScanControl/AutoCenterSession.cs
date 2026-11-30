// AutoCenterSession.cs
// U1（docs/UI_REDESIGN.md §6.2）: 自動センタリングの処理を画面から切り離したもの。アプリに 1 つ。
// 制御部（GuideController）、出力先（SynScan Pro / 模擬架台 / SatelliteTracker のボタン）への接続、校正、
// 自動補正の ON/OFF、制御設定と模擬設定、CSV ログ、設定ファイル（%APPDATA%\SynScanControl\autocenter.txt）。
// 画面（FormAutoCenter、今後の ISS 追尾パネル）はこれを共有する。公開メソッドは UI スレッドから呼ぶこと。
// 失敗は例外で返す（利用者に見せる文言は例外のメッセージ）。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SynScanControl
{
    /// <summary>補正の出力先。値は設定ファイルの順番と画面のコンボボックスの順番。</summary>
    public enum MountOutput { SynScanUdp = 0, Sim = 1, Buttons = 2 }

    /// <summary>接続できなかった（利用者向けの文言を持つ）。</summary>
    public class MountConnectException : Exception
    {
        public MountConnectException(string message) : base(message) { }
    }

    public sealed class AutoCenterSession : IDisposable
    {
        // ---------------------------------------------------------------- アプリに 1 つ

        private static AutoCenterSession current;

        /// <summary>現在のセッション（無ければ作り、設定を読む）。</summary>
        public static AutoCenterSession Current
        {
            get { return current ?? (current = new AutoCenterSession()); }
        }

        /// <summary>現在のセッション（無ければ null。作らない）。ISS 追尾パネルが使う。</summary>
        public static AutoCenterSession Existing { get { return current; } }

        /// <summary>自動補正を止め（rate 0 を送る）、接続を切ってセッションを捨てる。次の Current で作り直す。</summary>
        public static void ShutdownCurrent()
        {
            if (current == null) return;
            current.Dispose();
            current = null;
        }

        // ---------------------------------------------------------------- 状態

        private readonly GuideController controller = new GuideController();
        private IMountCorrector mount;
        private SimMountParams simParams = new SimMountParams();
        private Calibration savedGuide, savedMain;
        private AcMode prevMode = AcMode.Off;

        public GuideController Controller { get { return controller; } }
        public IMountCorrector Mount { get { return mount; } }
        public bool IsConnected { get { return mount != null; } }

        // 接続の設定（接続のときに使う。保存する）
        public MountOutput Output { get; set; } = MountOutput.SynScanUdp;
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 11881;
        /// <summary>案 A：SatelliteTracker で選んでいる速度段階の速さ [deg/s]。</summary>
        public double ButtonRate { get; set; } = 0.1;
        /// <summary>案 A：高度を SynScan Pro に問い合わせる（FR-G4）。</summary>
        public bool AltQuery { get; set; } = true;

        public const double ButtonRateMin = 0.001, ButtonRateMax = 5;

        /// <summary>利用者への最後の通知（接続、ログ、制御部のメッセージ、設定の読み書きの失敗）。</summary>
        public string LastMessage { get; private set; } = "";

        private AutoCenterSession()
        {
            controller.Message += m => { LastMessage = m; };
            Load();
        }

        // ---------------------------------------------------------------- 接続

        /// <summary>
        /// Output などの設定で出力先に接続する。接続済みなら先に切る。
        /// 接続できなければ MountConnectException（または他の例外）。案 A でボタンが見つからないときは false（知らせは表示済み）。
        /// </summary>
        public bool Connect()
        {
            Disconnect();
            if (Output == MountOutput.Sim)
            {
                mount = new SimMount(simParams, r => VideoSession.Get(r));
            }
            else if (Output == MountOutput.Buttons)
            {
                // 案 A: SatelliteTracker のボタン。高度は（つながれば）SynScan Pro に問い合わせるだけ
                SatelliteTracker_util.FindSatelliteTracker();
                if (SatelliteTracker_util.LeftButton == IntPtr.Zero) return false; // 見つからない旨は FindSatelliteTracker が表示済み
                SynScanAppClient q = null;
                if (AltQuery)
                {
                    q = new SynScanAppClient(Host.Trim(), Port);
                    if (q.Probe() == null) { q.Dispose(); q = null; LastMessage = "SynScan Pro に応答がないので、高度補正なしで動かします"; }
                }
                mount = new SatelliteTrackerButtons(ButtonRate, 200, 20, q);
            }
            else
            {
                var c = new SynScanAppClient(Host.Trim(), Port);
                var v = c.Probe();
                if (v == null)
                {
                    c.Dispose();
                    throw new MountConnectException("SynScan Pro から応答がありません。SynScan Pro が起動しているか、ホストとポートを確認してください。");
                }
                mount = c;
                LastMessage = "接続: " + v;
            }
            controller.Mount = mount;
            Save();
            return true;
        }

        /// <summary>自動補正を OFF にし、校正を中止して接続を切る。校正の後始末（rate 0）が終わっていなければ切らない。</summary>
        public void Disconnect()
        {
            if (controller.Enabled) controller.Disable("OFF");
            controller.AbortCalibration();
            if (controller.Calibrating) return;
            if (mount != null)
            {
                try { mount.Dispose(); } catch { }
                mount = null;
            }
            try { controller.Mount = null; } catch (InvalidOperationException) { }
        }

        // ---------------------------------------------------------------- 校正と自動補正

        /// <summary>校正を始める。その役割の映像が開いていなければ例外。</summary>
        public void StartCalibration(VideoRole role)
        {
            if (!VideoSession.Get(role).IsOpen)
                throw new InvalidOperationException((role == VideoRole.Guide ? "ガイド" : "メイン") + "映像の画面を開き、ISS 検出を ON にしてください。");
            controller.StartCalibration(role);
        }

        public void AbortCalibration() { controller.AbortCalibration(); }

        /// <summary>校正で各軸に送る角速度 [deg/s] と時間 [s]。</summary>
        public void GetCalibrationMove(VideoRole role, out double rate, out double sec)
        {
            var p = controller.Params;
            rate = role == VideoRole.Guide ? p.CalGuideRate : p.CalMainRate;
            sec = role == VideoRole.Guide ? p.CalGuideSec : p.CalMainSec;
        }

        public bool AutoEnabled { get { return controller.Enabled; } }

        /// <summary>自動補正の ON/OFF。ON にできなければ例外（OFF のまま）。</summary>
        public void SetAuto(bool on)
        {
            if (on) controller.Enable();
            else controller.Disable("OFF");
        }

        // ---------------------------------------------------------------- 設定

        public ControllerParams Params
        {
            get { return controller.Params; }
            set { controller.Params = value; Save(); }
        }

        /// <summary>模擬架台の設定（次の接続から有効）。</summary>
        public SimMountParams SimParams
        {
            get { return simParams; }
            set { simParams = value; Save(); }
        }

        // ---------------------------------------------------------------- ログ

        public string LogPath { get { return controller.LogPath; } }

        /// <summary>CSV ログを ドキュメント\SynScanControl\logs\autocenter_*.csv に書き始め、そのパスを返す。</summary>
        public string StartLog()
        {
            var dir = VideoSession.LogDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "autocenter_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
            controller.StartLog(path);
            LastMessage = "ログ: " + path;
            return path;
        }

        public void StopLog() { controller.StopLog(); }

        // 自動補正の ON の間は、ボタンを押さなくてもログを残す（自動補正、ガイドとメインの検出）。
        // 利用者が自分で始めたログはそのまま（止めない）。
        private bool autoLogActive, autoLogCenter, autoLogGuide, autoLogMain;
        private const int KeepLogFiles = 200;

        private void UpdateAutoLog(bool on)
        {
            if (on == autoLogActive) return;
            autoLogActive = on;
            var guide = VideoSession.Get(VideoRole.Guide);
            var main = VideoSession.Get(VideoRole.Main);
            if (on)
            {
                try
                {
                    Directory.CreateDirectory(VideoSession.LogDir);
                    PruneLogs();
                    autoLogCenter = LogPath == null;
                    if (autoLogCenter) StartLog();
                    autoLogGuide = guide.IsOpen && guide.DetectLogPath == null;
                    if (autoLogGuide) guide.StartDetectLog(Path.Combine(VideoSession.LogDir, guide.DefaultDetectLogName));
                    autoLogMain = main.IsOpen && main.DetectLogPath == null;
                    if (autoLogMain) main.StartDetectLog(Path.Combine(VideoSession.LogDir, main.DefaultDetectLogName));
                }
                catch (Exception ex) { LastMessage = "ログを開けません: " + ex.Message; }
            }
            else
            {
                if (autoLogCenter) StopLog();
                if (autoLogGuide) guide.StopDetectLog();
                if (autoLogMain) main.StopDetectLog();
                autoLogCenter = autoLogGuide = autoLogMain = false;
            }
        }

        /// <summary>ログのフォルダの CSV を新しい順に KeepLogFiles 個だけ残す。</summary>
        private static void PruneLogs()
        {
            try
            {
                var files = new DirectoryInfo(VideoSession.LogDir).GetFiles("*.csv");
                Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                for (int i = KeepLogFiles; i < files.Length; i++) { try { files[i].Delete(); } catch { } }
            }
            catch { }
        }

        // ---------------------------------------------------------------- 定期処理

        /// <summary>
        /// 画面の更新周期（200 ms）で呼ぶ。状態を返し、校正が変わったら保存し、ログを書き出す。
        /// 異常停止に入った最初の呼び出しだけ newFault に理由を入れる（それ以外は null）。
        /// </summary>
        public ControllerStatus Poll(out string newFault)
        {
            var st = controller.GetStatus();
            newFault = st.Mode == AcMode.Fault && prevMode != AcMode.Fault ? (st.Reason ?? "") : null;
            prevMode = st.Mode;
            if (controller.GuideCalibration != savedGuide || controller.MainCalibration != savedMain) Save();
            ApplyGuideAimShift();
            UpdateAutoLog(controller.Enabled);
            controller.FlushLog();
            return st;
        }

        /// <summary>
        /// 制御が「ガイドの照準点をメインの中心に合わせる」量を出していれば、ガイドの照準点を動かして保存する。
        /// 照準点が無ければ（ガイドは照準点が無いと目標が無い）何もしない。
        /// </summary>
        private void ApplyGuideAimShift()
        {
            double dx, dy;
            if (!controller.TakeGuideAimShift(out dx, out dy)) return;
            var g = VideoSession.Get(VideoRole.Guide);
            var s = g.Settings;
            if (g.Camera == null || s == null || !s.HasAim) return;
            g.SetAim(s.AimX + dx, s.AimY + dy);
            LastMessage = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ガイドの照準点をメインの中心に合わせました（{0:+0.0;-0.0}, {1:+0.0;-0.0} px）", dx, dy);
        }

        public static string ModeName(AcMode m)
        {
            switch (m)
            {
                case AcMode.Off: return "停止";
                case AcMode.Acquire: return "捕捉（ガイド）";
                case AcMode.Fine: return "精密（メイン）";
                case AcMode.Hold: return "待機（rate 0）";
                case AcMode.Manual: return "手動優先";
                case AcMode.Calibrating: return "校正中";
                case AcMode.Fault: return "異常停止";
                default: return m.ToString();
            }
        }

        // ---------------------------------------------------------------- 設定の保存

        private static string SettingsPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SynScanControl", "autocenter.txt");
            }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                foreach (var line in File.ReadAllLines(SettingsPath, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    switch (k)
                    {
                        case "output": Output = v == "sim" ? MountOutput.Sim : v == "buttons" ? MountOutput.Buttons : MountOutput.SynScanUdp; break;
                        case "button_rate": double br; if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out br) && br >= ButtonRateMin && br <= ButtonRateMax) ButtonRate = br; break;
                        case "alt_query": AltQuery = v != "0"; break;
                        case "host": Host = v; break;
                        case "port": int port; if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) && port >= 1 && port <= 65535) Port = port; break;
                        case "params": controller.Params = ControllerParams.FromText(v); break;
                        case "sim": simParams = PropertyText.FromText(new SimMountParams(), v); break;
                        case "cal_guide": controller.GuideCalibration = Calibration.Parse(v); break;
                        case "cal_main": controller.MainCalibration = Calibration.Parse(v); break;
                    }
                }
                savedGuide = controller.GuideCalibration;
                savedMain = controller.MainCalibration;
            }
            catch (Exception ex) { LastMessage = "設定を読めません: " + ex.Message; }
        }

        /// <summary>接続の設定、制御設定、模擬設定、校正の結果を保存する。</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                var lines = new List<string>
                {
                    "output=" + (Output == MountOutput.Sim ? "sim" : Output == MountOutput.Buttons ? "buttons" : "udp"),
                    "button_rate=" + ButtonRate.ToString(CultureInfo.InvariantCulture),
                    "alt_query=" + (AltQuery ? "1" : "0"),
                    "host=" + Host.Trim(),
                    "port=" + Port.ToString(CultureInfo.InvariantCulture),
                    "params=" + controller.Params.ToText(),
                    "sim=" + PropertyText.ToText(simParams),
                };
                if (controller.GuideCalibration != null) lines.Add("cal_guide=" + controller.GuideCalibration.ToText());
                if (controller.MainCalibration != null) lines.Add("cal_main=" + controller.MainCalibration.ToText());
                File.WriteAllLines(SettingsPath, lines, new UTF8Encoding(false));
                savedGuide = controller.GuideCalibration;
                savedMain = controller.MainCalibration;
            }
            catch (Exception ex) { LastMessage = "設定を保存できません: " + ex.Message; }
        }

        public void Dispose()
        {
            controller.Dispose(); // OFF にして rate 0 を送る
            if (mount != null) { try { mount.Dispose(); } catch { } mount = null; }
        }
    }

    /// <summary>公開プロパティを "名前=値,..." で読み書きする（SimMountParams 用）。</summary>
    public static class PropertyText
    {
        public static string ToText(object o)
        {
            var sb = new StringBuilder();
            foreach (var pi in o.GetType().GetProperties())
            {
                if (!pi.CanRead || !pi.CanWrite) continue;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(pi.Name).Append('=').Append(Convert.ToString(pi.GetValue(o), CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static T FromText<T>(T o, string text)
        {
            if (string.IsNullOrEmpty(text)) return o;
            foreach (var kv in text.Split(','))
            {
                int i = kv.IndexOf('=');
                if (i <= 0) continue;
                var pi = o.GetType().GetProperty(kv.Substring(0, i).Trim());
                if (pi == null || !pi.CanWrite) continue;
                try { pi.SetValue(o, Convert.ChangeType(kv.Substring(i + 1).Trim(), pi.PropertyType, CultureInfo.InvariantCulture)); }
                catch (FormatException) { }
            }
            return o;
        }
    }
}
