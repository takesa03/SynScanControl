// MountCorrector.cs
// Phase 4: 架台への補正指令の出口。制御部（GuideController）は「軸ごとの角速度指令」だけを使う（PLAN §5.2）。
//   IMountCorrector   … 出口の共通インターフェース
//   SynScanAppClient  … 案 C: SynScan Pro に SynScan App Protocol（UDP）で MoveAxis を送る（FR-G0）
//   SimMount          … 模擬架台。模擬カメラ SIM:0 / SIM:1 の点を、架台の動きと軌道のずれに合わせて動かす（閉ループ試験）
// 本アプリが送る動作コマンドは MoveAxis だけ（GOTO・追尾設定などは送らない）。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace SynScanControl
{
    public interface IMountCorrector : IDisposable
    {
        string Name { get; }
        bool IsConnected { get; }
        /// <summary>軸 axis（0 = 主軸、1 = 副軸）に rate [deg/s] を指令する。応答を確認できたら true。</summary>
        bool SetRate(int axis, double rate);
        /// <summary>このアプリが動かした（0 以外を送った）軸に rate 0 を送る。全軸で確認できたら true。</summary>
        bool StopMovedAxes();
        /// <summary>架台の方位・高度 [deg]。</summary>
        bool TryGetAltAz(out double az, out double alt);
        /// <summary>最後に送った（送ろうとした）rate。</summary>
        double LastRate(int axis);
        double LastRttMs { get; }
        /// <summary>連続して応答を確認できなかった回数（通信途絶の判定に使う）。</summary>
        int ConsecutiveFailures { get; }
        string LastError { get; }
    }

    // ------------------------------------------------------------------ 案 C: SynScan Pro（UDP）

    public sealed class SynScanAppClient : IMountCorrector
    {
        /// <summary>安全上の上限。制御部の上限とは別に、ここで必ず切る（参考: 架台の最大 0.92 deg/s）。</summary>
        public const double HardMaxRate = 1.0;

        private readonly object sync = new object();
        private readonly UdpClient udp;
        private readonly string suffix;
        private readonly bool[] moved = new bool[2];
        private readonly double[] lastRate = new double[2];
        private int failures;
        private double rtt;
        private string lastError = "";
        private bool disposed;

        public int TimeoutMs { get; set; }
        public int Retries { get; set; }
        public IPEndPoint Server { get; private set; }
        public string Name { get { return "SynScan Pro " + Server; } }

        public SynScanAppClient(string host, int port, int timeoutMs = 300, int retries = 2, string suffix = "")
        {
            IPAddress addr;
            if (!IPAddress.TryParse(host, out addr)) addr = Dns.GetHostAddresses(host)[0];
            Server = new IPEndPoint(addr, port);
            TimeoutMs = timeoutMs;
            Retries = retries;
            this.suffix = suffix ?? "";
            udp = new UdpClient(addr.AddressFamily);
            // 相手ポートが閉じているとき Windows は ICMP で受信を例外終了させるので無効化する
            const int SIO_UDP_CONNRESET = -1744830452;
            try { udp.Client.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null); } catch { }
            udp.Connect(Server);
        }

        public bool IsConnected { get { return !disposed && failures < 3; } }
        public double LastRttMs { get { return rtt; } }
        public int ConsecutiveFailures { get { return failures; } }
        public string LastError { get { return lastError; } }
        public double LastRate(int axis) { lock (sync) return lastRate[axis]; }

        /// <summary>接続確認（ServerVersion を問い合わせる。動作コマンドではない）。</summary>
        public string Probe()
        {
            return Request("ServerVersion");
        }

        public static string MoveAxisCommand(int axis, double rate)
        {
            return "MoveAxis," + axis.ToString(CultureInfo.InvariantCulture) + "," +
                rate.ToString("0.######", CultureInfo.InvariantCulture);
        }

        public bool SetRate(int axis, double rate)
        {
            if (axis != 0 && axis != 1) throw new ArgumentOutOfRangeException("axis");
            if (double.IsNaN(rate) || double.IsInfinity(rate)) rate = 0;
            rate = Math.Max(-HardMaxRate, Math.Min(HardMaxRate, rate));
            lock (sync)
            {
                if (rate != 0) moved[axis] = true; // 届いたか分からなくても、止めるときは送る
                lastRate[axis] = rate;
                var resp = Request(MoveAxisCommand(axis, rate));
                bool ok = IsOk(resp, "MoveAxis");
                if (ok && rate == 0) moved[axis] = false;
                return ok;
            }
        }

        public bool StopMovedAxes()
        {
            bool all = true;
            for (int axis = 0; axis < 2; axis++)
            {
                bool m;
                lock (sync) m = moved[axis];
                if (!m) continue;
                // UDP は届かないことがあるので、SetRate の再送に加えて 3 回まで繰り返す
                bool ok = false;
                for (int i = 0; i < 3 && !ok; i++) ok = SetRate(axis, 0);
                all &= ok;
            }
            return all;
        }

        public bool TryGetAltAz(out double az, out double alt)
        {
            az = alt = double.NaN;
            var v = ParseValues(Request("AzimuthAltitudeGet"));
            if (v == null || v.Length < 2) return false;
            az = v[0]; alt = v[1];
            return true;
        }

        /// <summary>送って応答を待つ。応答がなければ Retries 回まで再送する。失敗時は null。</summary>
        public string Request(string cmd)
        {
            lock (sync)
            {
                if (disposed) return null;
                var name = CommandName(cmd);
                var bytes = Encoding.ASCII.GetBytes(cmd + suffix);
                for (int attempt = 0; attempt <= Retries; attempt++)
                {
                    try
                    {
                        Drain();
                        long t0 = Stopwatch.GetTimestamp();
                        udp.Send(bytes, bytes.Length);
                        var resp = Receive(name, t0);
                        if (resp != null)
                        {
                            rtt = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                            failures = 0;
                            if (!resp.StartsWith("Ok", StringComparison.OrdinalIgnoreCase)) lastError = resp;
                            return resp;
                        }
                    }
                    catch (SocketException ex) { lastError = ex.Message; }
                    catch (ObjectDisposedException) { return null; }
                }
                failures++;
                lastError = "応答なし: " + cmd;
                return null;
            }
        }

        private string Receive(string name, long t0)
        {
            while (true)
            {
                double elapsed = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                int left = TimeoutMs - (int)elapsed;
                if (left <= 0) return null;
                if (!udp.Client.Poll(left * 1000, SelectMode.SelectRead)) return null;
                var any = new IPEndPoint(IPAddress.Any, 0);
                byte[] data;
                try { data = udp.Receive(ref any); }
                catch (SocketException) { continue; }
                var text = Encoding.ASCII.GetString(data).TrimEnd('\r', '\n', '\0');
                var f = text.Split(',');
                // 応答の 2 番目のフィールドがコマンド名。前の要求への遅れた応答は捨てる
                if (f.Length > 1 && !string.Equals(f[1].Trim(), name, StringComparison.OrdinalIgnoreCase)) continue;
                return text;
            }
        }

        private void Drain()
        {
            while (udp.Available > 0)
            {
                var any = new IPEndPoint(IPAddress.Any, 0);
                try { udp.Receive(ref any); } catch (SocketException) { return; }
            }
        }

        private static bool IsOk(string resp, string name)
        {
            return resp != null && resp.StartsWith("Ok", StringComparison.OrdinalIgnoreCase);
        }

        public static string CommandName(string cmd)
        {
            int i = cmd.IndexOf(',');
            return (i < 0 ? cmd : cmd.Substring(0, i)).Trim();
        }

        /// <summary>"Ok,Name,v1,v2,..." の数値を取り出す。失敗時は null。</summary>
        public static double[] ParseValues(string resp)
        {
            if (resp == null) return null;
            var f = resp.Split(',');
            if (f.Length < 3 || !f[0].Equals("Ok", StringComparison.OrdinalIgnoreCase)) return null;
            var list = new List<double>();
            for (int i = 2; i < f.Length; i++)
            {
                double v;
                if (!double.TryParse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return null;
                list.Add(v);
            }
            return list.ToArray();
        }

        public void Dispose()
        {
            if (disposed) return;
            try { StopMovedAxes(); } catch { }
            lock (sync)
            {
                disposed = true;
                udp.Dispose();
            }
        }
    }

    // ------------------------------------------------------------------ 模擬架台

    /// <summary>模擬架台の設定（PropertyGrid で編集する）。</summary>
    public sealed class SimMountParams
    {
        [Category("軌道のずれ"), DisplayName("時刻ずれ [s]"), Description("軌道方向のずれ = ISS の角速度 × 時刻ずれ。")]
        public double TimeErrorSec { get; set; } = 0.1;
        [Category("軌道のずれ"), DisplayName("直交方向のずれ [deg]")]
        public double CrossOffsetDeg { get; set; } = 0.02;
        [Category("軌道のずれ"), DisplayName("最大角速度 [deg/s]"), Description("最接近時の ISS の角速度。")]
        public double MaxSpeedDegPerSec { get; set; } = 0.9;
        [Category("軌道のずれ"), DisplayName("最接近の時刻 [s]"), Description("模擬開始からの秒数。")]
        public double ClosestSec { get; set; } = 60;
        [Category("軌道のずれ"), DisplayName("変化の時間幅 [s]"), Description("角速度 = 最大 / (1 + ((t − 最接近) / 幅)^2)。")]
        public double WidthSec { get; set; } = 20;
        [Category("軌道のずれ"), DisplayName("進行方向 [deg]"), Description("架台の軸 0/1 の平面での進行方向。")]
        public double DirectionDeg { get; set; } = 30;

        [Category("架台"), DisplayName("反応の遅れ [ms]")]
        public double LatencyMs { get; set; } = 150;
        [Category("架台"), DisplayName("角速度の倍率"), Description("指令に対する実際の角速度の比（モデル誤差の試験）。")]
        public double RateScale { get; set; } = 1.0;
        [Category("架台"), DisplayName("最低高度 [deg]")]
        public double AltMinDeg { get; set; } = 20;
        [Category("架台"), DisplayName("最高高度 [deg]"), Description("最接近時の高度。方位軸の動きは cos(高度) 倍になる。")]
        public double AltMaxDeg { get; set; } = 70;

        [Category("ガイド (SIM:0)"), DisplayName("倍率 [px/deg]")]
        public double GuideScale { get; set; } = 1000;
        [Category("ガイド (SIM:0)"), DisplayName("回転 [deg]")]
        public double GuideRotationDeg { get; set; } = 20;
        [Category("ガイド (SIM:0)"), DisplayName("反転")]
        public bool GuideFlip { get; set; } = false;

        [Category("メイン (SIM:1)"), DisplayName("倍率 [px/deg]")]
        public double MainScale { get; set; } = 7200;
        [Category("メイン (SIM:1)"), DisplayName("回転 [deg]")]
        public double MainRotationDeg { get; set; } = -35;
        [Category("メイン (SIM:1)"), DisplayName("反転")]
        public bool MainFlip { get; set; } = true;

        [Category("見失い"), DisplayName("隠す開始 [s]"), Description("0 以下で無効。両方の映像から点を消す。")]
        public double HideFromSec { get; set; } = 0;
        [Category("見失い"), DisplayName("隠す長さ [s]")]
        public double HideSec { get; set; } = 2;

        [Category("天頂付近"), DisplayName("追尾の遅れの最大 [deg]"),
         Description("最接近の前後で、追尾（SatelliteTracker）が架台の速さの上限で追いつけず、軸 0 が遅れる量の最大。0 で無効。" +
                     "遅れている間は軸 0 の補正も効かない（架台が上限で回っている）。過ぎると追いついて遅れが 0 に戻る。")]
        public double ZenithLagDeg { get; set; } = 0;
        [Category("天頂付近"), DisplayName("追いつけない時間の半分 [s]")]
        public double ZenithSatSec { get; set; } = 6;

        public SimMountParams Clone() { return (SimMountParams)MemberwiseClone(); }
    }

    /// <summary>
    /// 模擬架台。架台の角度 θ（追尾からのずれ、deg）を指令された角速度で積分し、
    /// ISS の真のずれ e(t) との差を、カメラごとの 2x2 行列で画素に変換して模擬カメラに描かせる。
    ///   画素 = 照準点 + J × S(alt) × (e − θ)、S = diag(cos(alt), 1)（経緯台の方位軸）
    /// </summary>
    public sealed class SimMount : IMountCorrector
    {
        private readonly object sync = new object();
        private readonly SimMountParams p;
        private readonly Func<VideoRole, ISimView> forms;
        private readonly Thread thread;
        private volatile bool run = true;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly double[] theta = new double[2];
        private readonly double[] applied = new double[2];
        private readonly double[] lastRate = new double[2];
        private readonly bool[] moved = new bool[2];
        private readonly Queue<KeyValuePair<double, double[]>> pending = new Queue<KeyValuePair<double, double[]>>();
        private string lastError = "";

        public string Name { get { return "模擬架台"; } }
        public bool IsConnected { get { return run; } }
        public double LastRttMs { get { return 0; } }
        public int ConsecutiveFailures { get { return 0; } }
        public string LastError { get { return lastError; } }
        public double ElapsedSec { get { return clock.Elapsed.TotalSeconds; } }

        public SimMount(SimMountParams p, Func<VideoRole, ISimView> forms)
        {
            this.p = p.Clone();
            this.forms = forms;
            thread = new Thread(Loop) { IsBackground = true, Name = "SimMount" };
            thread.Start();
        }

        public double LastRate(int axis) { lock (sync) return lastRate[axis]; }

        public bool SetRate(int axis, double rate)
        {
            if (axis != 0 && axis != 1) throw new ArgumentOutOfRangeException("axis");
            if (double.IsNaN(rate) || double.IsInfinity(rate)) rate = 0;
            rate = Math.Max(-SynScanAppClient.HardMaxRate, Math.Min(SynScanAppClient.HardMaxRate, rate));
            lock (sync)
            {
                lastRate[axis] = rate;
                moved[axis] = rate != 0;
                var r = (double[])lastRate.Clone();
                pending.Enqueue(new KeyValuePair<double, double[]>(ElapsedSec + p.LatencyMs / 1000.0, r));
            }
            return true;
        }

        public bool StopMovedAxes()
        {
            for (int a = 0; a < 2; a++)
            {
                bool m;
                lock (sync) m = moved[a];
                if (m) SetRate(a, 0);
            }
            return true;
        }

        public bool TryGetAltAz(out double az, out double alt)
        {
            double t = ElapsedSec;
            alt = Altitude(t);
            lock (sync) az = 180 + theta[0];
            return true;
        }

        public void GetState(out double t, out double th0, out double th1, out double e0, out double e1)
        {
            t = ElapsedSec;
            lock (sync) { th0 = theta[0]; th1 = theta[1]; }
            IssOffset(t, out e0, out e1);
            e0 += ZenithLag(t);
        }

        private double Speed(double t)
        {
            double u = (t - p.ClosestSec) / Math.Max(1e-3, p.WidthSec);
            return p.MaxSpeedDegPerSec / (1 + u * u);
        }

        private double Altitude(double t)
        {
            double u = (t - p.ClosestSec) / Math.Max(1e-3, p.WidthSec);
            return p.AltMinDeg + (p.AltMaxDeg - p.AltMinDeg) / (1 + u * u);
        }

        /// <summary>ISS の真のずれ（架台の軸の角度、deg）。</summary>
        private void IssOffset(double t, out double e0, out double e1)
        {
            double along = Speed(t) * p.TimeErrorSec;
            double d = p.DirectionDeg * Math.PI / 180;
            e0 = along * Math.Cos(d) - p.CrossOffsetDeg * Math.Sin(d);
            e1 = along * Math.Sin(d) + p.CrossOffsetDeg * Math.Cos(d);
        }

        private bool Saturated(double t)
        {
            return p.ZenithLagDeg > 0 && Math.Abs(t - p.ClosestSec) < p.ZenithSatSec;
        }

        /// <summary>天頂付近の追尾の遅れ（軸 0、deg）。最接近で最大、前後 ZenithSatSec で 0（三角形）。</summary>
        private double ZenithLag(double t)
        {
            if (!Saturated(t)) return 0;
            return p.ZenithLagDeg * (1 - Math.Abs(t - p.ClosestSec) / p.ZenithSatSec);
        }

        private void Loop()
        {
            double prev = ElapsedSec;
            while (run)
            {
                Thread.Sleep(5);
                double t = ElapsedSec, dt = t - prev;
                prev = t;
                double th0, th1;
                lock (sync)
                {
                    while (pending.Count > 0 && pending.Peek().Key <= t)
                    {
                        var r = pending.Dequeue().Value;
                        applied[0] = r[0]; applied[1] = r[1];
                    }
                    // 天頂付近で追尾が上限に張り付いている間は、軸 0 の補正も効かない
                    if (!Saturated(t)) theta[0] += applied[0] * p.RateScale * dt;
                    theta[1] += applied[1] * p.RateScale * dt;
                    th0 = theta[0]; th1 = theta[1];
                }
                double e0, e1;
                IssOffset(t, out e0, out e1);
                e0 += ZenithLag(t);
                double c = Math.Cos(Altitude(t) * Math.PI / 180);
                double s0 = (e0 - th0) * c, s1 = e1 - th1;
                bool hidden = p.HideFromSec > 0 && t >= p.HideFromSec && t < p.HideFromSec + p.HideSec;
                Draw(VideoRole.Guide, s0, s1, p.GuideScale, p.GuideRotationDeg, p.GuideFlip, 2.5, 230, hidden);
                Draw(VideoRole.Main, s0, s1, p.MainScale, p.MainRotationDeg, p.MainFlip, 8, 120, hidden);
            }
        }

        private void Draw(VideoRole role, double s0, double s1, double scale, double rotDeg, bool flip,
            double sigma, double amp, bool hidden)
        {
            var f = forms(role);
            if (f == null) return;
            double tx, ty;
            if (!f.TryGetTarget(out tx, out ty)) return;
            double r = rotDeg * Math.PI / 180, cs = Math.Cos(r), sn = Math.Sin(r);
            double y1 = flip ? -s1 : s1;
            double x = tx + scale * (cs * s0 - sn * y1);
            double y = ty + scale * (sn * s0 + cs * y1);
            try
            {
                if (!f.TrySimSetObject(x, y, sigma, amp, hidden ? 0 : 1))
                    lastError = (role == VideoRole.Guide ? "ガイド" : "メイン") + "が模擬カメラではありません";
            }
            catch (Exception ex) { lastError = ex.Message; }
        }

        public void Dispose()
        {
            run = false;
            thread.Join(500);
            foreach (VideoRole role in new[] { VideoRole.Guide, VideoRole.Main })
            {
                var f = forms(role);
                try { if (f != null) f.TrySimSetObject(0, 0, 0, 0, -1); } catch { }
            }
        }
    }
}
