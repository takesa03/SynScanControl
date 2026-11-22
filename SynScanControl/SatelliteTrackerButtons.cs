// SatelliteTrackerButtons.cs
// Phase 4 案 A（FR-G10、予備の出力経路）: SatelliteTracker の Slewing のオフセットボタンを押して補正する。
// ボタンは「押している間だけ、SatelliteTracker で選んだ速度段階の一定速度で動く」ので、
// 指令の角速度を「周期ごとに押す時間の割合」（PWM）に変える。割合 = |rate| / ButtonRate。
// 短すぎる押下は次の周期へ持ち越す（シグマデルタ）ので、長い目で見た平均の角速度は指令どおりになる。
// 向き・倍率は校正（GuideController）で吸収されるため、ButtonRate は「指令の上限より大きい」ことだけが必要。
// 軸 0 = 右(+)/左(−)、軸 1 = 上(+)/下(−)。速度段階はこのクラスでは変えない（SatelliteTracker 側で選んでおく）。
using System;
using System.Diagnostics;
using System.Threading;

namespace SynScanControl
{
    public sealed class SatelliteTrackerButtons : IMountCorrector
    {
        private readonly object sync = new object();
        private readonly double[] lastRate = new double[2];
        private readonly double[] accMs = new double[2];
        private readonly Thread thread;
        private volatile bool run = true;
        private readonly SynScanAppClient query; // 高度の問い合わせだけに使う（任意。動作コマンドは送らない）
        private string lastError = "";

        /// <summary>SatelliteTracker で選んでいる速度段階の角速度 [deg/s]（押しっぱなしのときの速さ）。</summary>
        public double ButtonRate { get; private set; }
        public int PeriodMs { get; private set; }
        public int MinPressMs { get; private set; }

        public string Name { get { return string.Format("SatelliteTracker ボタン（{0} deg/s、周期 {1} ms）", ButtonRate, PeriodMs); } }
        public bool IsConnected { get { return run && HandlesOk(); } }
        public double LastRttMs { get { return query != null ? query.LastRttMs : 0; } }
        public int ConsecutiveFailures { get { return HandlesOk() ? 0 : 99; } }
        public string LastError { get { return lastError; } }

        public SatelliteTrackerButtons(double buttonRate, int periodMs = 200, int minPressMs = 20, SynScanAppClient altQuery = null)
        {
            if (buttonRate <= 0) throw new ArgumentException("ボタンの角速度は正の値");
            if (!HandlesOk()) throw new InvalidOperationException("SatelliteTracker の方向ボタンが見つかりません");
            ButtonRate = buttonRate;
            PeriodMs = Math.Max(50, periodMs);
            MinPressMs = Math.Max(5, minPressMs);
            query = altQuery;
            thread = new Thread(Loop) { IsBackground = true, Name = "SatelliteTrackerButtons", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        private static bool HandlesOk()
        {
            return SatelliteTracker_util.LeftButton != IntPtr.Zero && SatelliteTracker_util.RightButton != IntPtr.Zero
                && SatelliteTracker_util.UpButton != IntPtr.Zero && SatelliteTracker_util.DownButton != IntPtr.Zero;
        }

        public double LastRate(int axis) { lock (sync) return lastRate[axis]; }

        public bool SetRate(int axis, double rate)
        {
            if (axis != 0 && axis != 1) throw new ArgumentOutOfRangeException("axis");
            if (double.IsNaN(rate) || double.IsInfinity(rate)) rate = 0;
            lock (sync)
            {
                if (rate == 0 || Math.Sign(rate) != Math.Sign(lastRate[axis])) accMs[axis] = 0;
                lastRate[axis] = rate;
            }
            return HandlesOk();
        }

        public bool StopMovedAxes()
        {
            lock (sync) { lastRate[0] = lastRate[1] = 0; accMs[0] = accMs[1] = 0; }
            ReleaseAll();
            return true;
        }

        public bool TryGetAltAz(out double az, out double alt)
        {
            az = alt = double.NaN;
            return query != null && query.TryGetAltAz(out az, out alt);
        }

        private static string Code(int axis, double rate)
        {
            return axis == 0 ? (rate > 0 ? "R" : "L") : (rate > 0 ? "U" : "D");
        }

        private void Loop()
        {
            var sw = Stopwatch.StartNew();
            double next = 0;
            var pressed = new string[2];
            var releaseAt = new double[2];
            while (run)
            {
                double now = sw.Elapsed.TotalMilliseconds;
                // 押している軸を、決めた時刻に離す（指令が 0 / 逆向きになったらすぐ離す）
                for (int a = 0; a < 2; a++)
                {
                    if (pressed[a] == null) continue;
                    double r; lock (sync) r = lastRate[a];
                    bool cancel = r == 0 || Code(a, r) != pressed[a];
                    if (cancel || now >= releaseAt[a])
                    {
                        // 次の周期も押し続けるなら離さない（ボタンを押しっぱなしにする）
                        if (!cancel && now >= next) { }
                        else { Send("~" + pressed[a]); pressed[a] = null; }
                    }
                }
                if (now >= next)
                {
                    next = Math.Max(next + PeriodMs, now);
                    for (int a = 0; a < 2; a++)
                    {
                        double r, ms;
                        lock (sync)
                        {
                            r = lastRate[a];
                            accMs[a] += Math.Min(1.0, Math.Abs(r) / ButtonRate) * PeriodMs;
                            ms = accMs[a] >= MinPressMs ? Math.Min(accMs[a], PeriodMs) : 0;
                            accMs[a] -= ms;
                            if (accMs[a] > PeriodMs) accMs[a] = PeriodMs; // 飽和時に溜めすぎない
                        }
                        if (r == 0 || ms <= 0)
                        {
                            if (pressed[a] != null) { Send("~" + pressed[a]); pressed[a] = null; }
                            continue;
                        }
                        string code = Code(a, r);
                        if (pressed[a] != code)
                        {
                            if (pressed[a] != null) Send("~" + pressed[a]);
                            Send(code);
                            pressed[a] = code;
                        }
                        releaseAt[a] = now + ms;
                    }
                }
                Thread.Sleep(2);
            }
            foreach (var p in pressed) if (p != null) Send("~" + p);
        }

        private void Send(string code)
        {
            try { SatelliteTracker_util.Move(code); }
            catch (Exception ex) { lastError = ex.Message; }
        }

        private static void ReleaseAll()
        {
            foreach (var c in new[] { "~R", "~L", "~U", "~D" })
            {
                try { SatelliteTracker_util.Move(c); } catch { }
            }
        }

        public void Dispose()
        {
            run = false;
            if (thread != null) thread.Join(1000);
            ReleaseAll();
            if (query != null) query.Dispose();
        }
    }
}
