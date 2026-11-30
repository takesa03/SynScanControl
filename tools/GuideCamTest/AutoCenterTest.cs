// AutoCenterTest.cs
// Phase 4 の閉ループ試験: 模擬カメラ SIM:0（ガイド）と SIM:1（メイン）を開き、模擬架台と GuideController をつないで
// 校正 → 自動センタリングを画面なしで実行し、モードの推移とメイン中心からの誤差をまとめる。
//   GuideCamTest autocenter --seconds 120 [--p k=v,...] [--sim k=v,...] [--csv path] [--guide-aim x,y] [--guide-misalign dx,dy]
using System.Diagnostics;
using System.Globalization;
using SynScanControl;

namespace GuideCamTest;

internal static class AutoCenterTest
{
    private sealed class View : ISimView
    {
        public GuideCamera Cam;
        public double Tx, Ty;          // 模擬の像を描く基準（光学系の中心。メインの中心に合っている）
        public double AimX, AimY;      // 補正の目標として渡す照準点（ずれていることがある）
        public bool TryGetTarget(out double tx, out double ty) { tx = Tx; ty = Ty; return true; }
        public bool TrySimSetObject(double x, double y, double sigma, double amplitude, int visible)
        {
            try { return Cam.SimSetObject(x, y, sigma, amplitude, visible); }
            catch (ObjectDisposedException) { return false; }
        }
    }

    public static int Run(Dictionary<string, string> opt)
    {
        double seconds = Program.D(opt, "--seconds", 120);
        var prm = ControllerParams.FromText(opt.TryGetValue("--p", out var pt) ? pt : "");
        var simP = PropertyTextLite.FromText(new SimMountParams(), opt.TryGetValue("--sim", out var st) ? st : "");
        double gx = 900, gy = 500, misX = 0, misY = 0;
        if (opt.TryGetValue("--guide-misalign", out var gm))
        {
            var a = gm.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            misX = a[0]; misY = a[1];
        }
        if (opt.TryGetValue("--guide-aim", out var ga))
        {
            var a = ga.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            gx = a[0]; gy = a[1];
        }

        using var guideCam = new GuideCamera("SIM:0");
        using var mainCam = new GuideCamera("SIM:1");
        // --guide-misalign: ガイドの照準点がメインの中心（ガイド上）からずれている量 [px]（実機で照準点を目で合わせたときの誤差）
        var guide = new View { Cam = guideCam, Tx = gx, Ty = gy, AimX = gx, AimY = gy };
        var main = new View { Cam = mainCam, Tx = 960, Ty = 540, AimX = 960, AimY = 540 };
        foreach (var c in new[] { guideCam, mainCam })
        {
            c.SetControl(GcControl.ExposureUs, 33333); // 30 fps
        }
        guideCam.SetDetect(GuideCamera.DefaultDetectParams(GcDetectMode.Point));
        mainCam.SetDetect(GuideCamera.DefaultDetectParams(GcDetectMode.Extended));

        // 架台が動く前から模擬の位置に描かせるため、先に模擬架台を作る
        using var sim = new SimMount(simP, r => r == VideoRole.Guide ? guide : main);
        guideCam.Start();
        mainCam.Start();

        bool run = true;
        var threads = new List<Thread>();
        foreach (var (cam, role, view) in new[] { (guideCam, VideoRole.Guide, guide), (mainCam, VideoRole.Main, main) })
        {
            var t = new Thread(() =>
            {
                long last = 0;
                while (run)
                {
                    try
                    {
                        if (!cam.GetDetection(out var d, last, 200)) continue;
                        last = d.frameNo;
                        DetectionBus.Publish(role, d, true, view.AimX, view.AimY);
                    }
                    catch (ObjectDisposedException) { return; }
                }
            }) { IsBackground = true };
            t.Start();
            threads.Add(t);
        }

        using var ctl = new GuideController { Params = prm };
        ctl.Message += m => Console.WriteLine($"[{sim.ElapsedSec,6:0.0}s] 通知: {m.Replace("\r\n", " ")}");
        ctl.Mount = sim;
        if (opt.TryGetValue("--csv", out var csv)) ctl.StartLog(csv);
        Console.WriteLine("制御設定: " + prm.ToText());
        Console.WriteLine("模擬設定: " + PropertyTextLite.ToText(simP));
        Thread.Sleep(1500); // 検出が安定するまで

        // ---- 校正（ガイド → メイン）
        foreach (var role in new[] { VideoRole.Guide, VideoRole.Main })
        {
            ctl.StartCalibration(role);
            while (ctl.Calibrating) Thread.Sleep(50);
            var cal = role == VideoRole.Guide ? ctl.GuideCalibration : ctl.MainCalibration;
            if (cal == null && role == VideoRole.Main)
            {
                // 実運用の手順: ガイドで捕捉（メインの視野へ寄せる）→ OFF → メインを校正
                Console.WriteLine($"[{sim.ElapsedSec,6:0.0}s] メインに無いので、ガイドで 8 秒捕捉してから校正し直す");
                ctl.Enable();
                Thread.Sleep(8000);
                ctl.Disable("メイン校正の前");
                ctl.StartCalibration(role);
                while (ctl.Calibrating) Thread.Sleep(50);
                cal = ctl.MainCalibration;
            }
            if (cal == null) { Console.WriteLine($"{role} の校正に失敗"); run = false; return 1; }
            double scale = role == VideoRole.Guide ? simP.GuideScale : simP.MainScale;
            double rot = role == VideoRole.Guide ? simP.GuideRotationDeg : simP.MainRotationDeg;
            bool flip = role == VideoRole.Guide ? simP.GuideFlip : simP.MainFlip;
            sim.TryGetAltAz(out _, out double alt);
            TrueMatrix(scale, rot, flip, alt, simP.RateScale, out double t00, out double t01, out double t10, out double t11);
            Console.WriteLine($"[{sim.ElapsedSec,6:0.0}s] {role} 校正: [{cal.J00:0.0} {cal.J01:0.0}; {cal.J10:0.0} {cal.J11:0.0}]" +
                $"  真値（高度 {alt:0.0}°）: [{t00:0.0} {t01:0.0}; {t10:0.0} {t11:0.0}]" +
                $"  誤差 {MatErr(cal, t00, t01, t10, t11) * 100:0.0}%");
        }

        // ---- 自動センタリング
        // 照準点のずれは校正の後に入れる（実機では校正のときに手で目標をメインに入れるので、校正はずれの影響を受けない）
        guide.AimX = gx + misX; guide.AimY = gy + misY;
        if (misX != 0 || misY != 0) Console.WriteLine($"ガイドの照準点のずれ ({misX:+0;-0}, {misY:+0;-0}) px");
        ctl.Enable();
        double t0 = sim.ElapsedSec;
        Console.WriteLine($"[{t0,6:0.0}s] 自動センタリング ON");
        var sw = Stopwatch.StartNew();
        AcMode prev = AcMode.Off;
        int switches = 0, fineSamples = 0, samples = 0;
        double firstFine = double.NaN;
        var mainErr = new List<double>();
        double nextReport = 5;
        double binSum = 0, binMax = 0; int binN = 0, binFine = 0;
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            Thread.Sleep(50);
            var s = ctl.GetStatus();
            double t = sim.ElapsedSec;
            if (s.Mode != prev)
            {
                Console.WriteLine($"[{t,6:0.0}s] モード {prev} → {s.Mode}  {s.Reason}");
                if (prev != AcMode.Off) switches++;
                prev = s.Mode;
                if (s.Mode == AcMode.Fine && double.IsNaN(firstFine)) firstFine = t;
            }
            if (s.Mode == AcMode.Fault) break;
            // アプリと同じく、ガイドの照準点の自動合わせを反映する（AutoCenterSession.ApplyGuideAimShift）
            if (ctl.TakeGuideAimShift(out double adx, out double ady))
            {
                guide.AimX += adx; guide.AimY += ady;
                Console.WriteLine($"[{t,6:0.0}s] ガイドの照準点を ({adx:+0.0;-0.0}, {ady:+0.0;-0.0}) 動かす → ずれ ({guide.AimX - guide.Tx:+0.0;-0.0}, {guide.AimY - guide.Ty:+0.0;-0.0})");
            }
            samples++;
            // 真の誤差（メイン画素）を模擬の状態から計算する（検出に頼らない）
            sim.GetState(out _, out double th0, out double th1, out double e0, out double e1);
            sim.TryGetAltAz(out _, out double altNow);
            TrueMatrix(simP.MainScale, simP.MainRotationDeg, simP.MainFlip, altNow, 1, out double m00, out double m01, out double m10, out double m11);
            // 画素 = 目標 + J × (θ − e)（TrueMatrix は dp/dθ）
            double dx = m00 * (th0 - e0) + m01 * (th1 - e1), dy = m10 * (th0 - e0) + m11 * (th1 - e1);
            double err = Math.Sqrt(dx * dx + dy * dy);
            if (s.Mode == AcMode.Fine) { fineSamples++; mainErr.Add(err); binFine++; }
            binSum += err * err; binMax = Math.Max(binMax, err); binN++;
            if (sw.Elapsed.TotalSeconds >= nextReport)
            {
                nextReport += 5;
                Console.WriteLine($"[{t,6:0.0}s] {ModeShort(s.Mode),-8} 真の誤差 RMS {Math.Sqrt(binSum / Math.Max(1, binN)),7:0.0} 最大 {binMax,7:0.0} px  精密 {100.0 * binFine / Math.Max(1, binN),3:0}%" +
                    $"  指令 ({s.Cmd0:+0.0000;-0.0000}, {s.Cmd1:+0.0000;-0.0000})  積分 ({s.Int0:+0.0000;-0.0000}, {s.Int1:+0.0000;-0.0000})  高度 {s.AltDeg:0.0}°  ISS 速さ×Δt=({e0:+0.0000;-0.0000},{e1:+0.0000;-0.0000})°");
                binSum = binMax = 0; binN = binFine = 0;
            }
        }
        ctl.Disable("試験終了");
        run = false;
        foreach (var t in threads) t.Join(500);
        ctl.StopLog();

        mainErr.Sort();
        Console.WriteLine();
        Console.WriteLine($"結果: 精密に入るまで {(double.IsNaN(firstFine) ? "入らず" : (firstFine - t0).ToString("0.0") + " s")}" +
            $"  モード切替 {switches} 回  精密の割合 {100.0 * fineSamples / Math.Max(1, samples):0.0}%");
        if (mainErr.Count > 0)
        {
            double rms = Math.Sqrt(mainErr.Sum(v => v * v) / mainErr.Count);
            Console.WriteLine($"精密中のメイン誤差（真値）: RMS {rms:0.0} px  中央値 {mainErr[mainErr.Count / 2]:0.0}  95% {mainErr[(int)(mainErr.Count * 0.95)]:0.0}  最大 {mainErr[^1]:0.0} px" +
                $"（メイン倍率 {simP.MainScale} px/deg = {3600 / simP.MainScale:0.00}\"/px）");
        }
        Console.WriteLine($"最後の指令: ({sim.LastRate(0)}, {sim.LastRate(1)})（OFF 後は 0 のはず）");
        return 0;
    }

    /// <summary>模擬の真の dp/dθ（px/deg）。画素 = 目標 + scale × R × F × S × (e − θ) なので dp/dθ = −scale × R × F × S。</summary>
    private static void TrueMatrix(double scale, double rotDeg, bool flip, double altDeg, double rateScale,
        out double j00, out double j01, out double j10, out double j11)
    {
        double r = rotDeg * Math.PI / 180, cs = Math.Cos(r), sn = Math.Sin(r);
        double f = flip ? -1 : 1, c = Math.Cos(altDeg * Math.PI / 180);
        double k = -scale * rateScale;
        j00 = k * cs * c; j01 = k * (-sn) * f;
        j10 = k * sn * c; j11 = k * cs * f;
    }

    private static double MatErr(Calibration c, double t00, double t01, double t10, double t11)
    {
        double d = Math.Sqrt(Sq(c.J00 - t00) + Sq(c.J01 - t01) + Sq(c.J10 - t10) + Sq(c.J11 - t11));
        return d / Math.Sqrt(Sq(t00) + Sq(t01) + Sq(t10) + Sq(t11));
    }

    private static double Sq(double v) => v * v;

    private static string ModeShort(AcMode m) => m switch
    {
        AcMode.Acquire => "捕捉",
        AcMode.Fine => "精密",
        AcMode.Hold => "待機",
        AcMode.Manual => "手動",
        AcMode.Calibrating => "校正",
        AcMode.Fault => "異常",
        _ => m.ToString(),
    };
}

/// <summary>FormAutoCenter の PropertyText と同じ（WinForms を持ち込まないための複製）。</summary>
internal static class PropertyTextLite
{
    public static string ToText(object o) =>
        string.Join(",", o.GetType().GetProperties().Where(p => p.CanRead && p.CanWrite)
            .Select(p => p.Name + "=" + Convert.ToString(p.GetValue(o), CultureInfo.InvariantCulture)));

    public static T FromText<T>(T o, string text)
    {
        if (string.IsNullOrEmpty(text)) return o;
        foreach (var kv in text.Split(','))
        {
            int i = kv.IndexOf('=');
            if (i <= 0) continue;
            var pi = o.GetType().GetProperty(kv[..i].Trim());
            if (pi == null || !pi.CanWrite) { Console.Error.WriteLine("不明な設定: " + kv); continue; }
            pi.SetValue(o, Convert.ChangeType(kv[(i + 1)..].Trim(), pi.PropertyType, CultureInfo.InvariantCulture));
        }
        return o;
    }
}
