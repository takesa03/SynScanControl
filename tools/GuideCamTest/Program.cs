using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using SynScanControl;

namespace GuideCamTest;

/// <summary>
/// ガイドカメラ C API の試験。Phase 1 の計測（取得 fps、遅延、CPU 使用率）にも使う。
///   GuideCamTest list
///   GuideCamTest run SIM:0 --seconds 10 --roi 0,0,640,480,1 --exp 20000 --read-fps 30
/// </summary>
internal static class Program
{
    private const string Usage = """
        GuideCamTest — ガイドカメラ C API の試験

          GuideCamTest list [共通オプション]
          GuideCamTest windows                 取り込めるウィンドウの一覧（ID は WIN:0x...）
          GuideCamTest run <ID> [オプション]
          GuideCamTest stress <ID> [--seconds n]

        ID の例: QHY:<ID>、SVB:<シリアル>、SIM:0、WIN:0x1234AB、"WIN:title=SharpCap"、"SER:D:\rec\a.ser"

        共通オプション:
          --dll-dir <dir>     SVBONYDLL.dll のフォルダ（既定 <repo>\SynScanControl\bin\Release）
          --sdk-dir <dir>     メーカー SDK の DLL を探す追加フォルダ（複数指定可）

        run のオプション:
          --seconds <n>       取得する秒数（既定 10）
          --roi x,y,w,h,bin   ROI（ビニング後の座標。既定は全画面）
          --exp <us>          露出（マイクロ秒）
          --gain <n>          ゲイン
          --usb <n>           USB トラフィック（QHY）
          --speed <n>         速度（QHY: 転送速度、SVBONY: 0 低 1 中 2 高）
          --fps-limit <n>     取得 fps の上限（ソフトウェア）
          --read-fps <n>      読み出し側の頻度（表示や処理の代わり。既定 0 = 届いた分すべて）
          --save <file.pgm>   最後のフレームを PGM で保存（RAW のまま）
          --record <file.ser> 取得したフレームを SER に録画
          --play-speed <x>    SER 再生の速度（1 = 記録時の速さ）

          GuideCamTest detect <ID> [オプション]   ISS の検出（Phase 3）
          --mode point|extended  point = ガイド（点状・飽和）、extended = メイン（広がった像）。既定 point
          --p name=value,...  検出設定の上書き（例 minArea=5,sigma=4,maxJump=60）
          --aim x,y           照準点（全画面座標）。CSV に誤差を書く
          --csv <file>        全フレームの検出結果を CSV に書き出す
          --once 1            SER を先頭から最後まで 1 周だけ処理する（--play-speed 20 で速く回せる）
          --seconds、--roi、--fps-limit、--play-speed は run と同じ

          GuideCamTest autocenter [オプション]    自動センタリングの閉ループ試験（Phase 4、SIM:0 + SIM:1 + 模擬架台）
          --seconds <n>       自動センタリングを続ける秒数（既定 120。校正の時間は含まない）
          --p name=value,...  制御設定の上書き（ControllerParams の名前。例 MainKp=1.2,GuideKi=0.3）
          --sim name=value,...  模擬架台の設定（SimMountParams の名前。例 TimeErrorSec=0.2,HideFromSec=90）
          --guide-aim x,y     ガイドの照準点（既定 900,500）
          --csv <file>        制御ログ（CSV）

        注意: SharpCap が使用中のカメラは指定しないでください（メインカメラ Mars-C II など）。
        """;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Length == 0 || args[0] is "-h" or "--help") { Console.WriteLine(Usage); return 0; }

        string dllDir = null;
        var sdkDirs = new List<string>();
        var opt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pos = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--"))
            {
                if (i + 1 >= args.Length) { Console.Error.WriteLine($"{args[i]} に値がありません"); return 2; }
                var k = args[i]; var v = args[++i];
                if (k == "--dll-dir") dllDir = v;
                else if (k == "--sdk-dir") sdkDirs.Add(Path.GetFullPath(v));
                else opt[k] = v;
            }
            else pos.Add(args[i]);
        }

        dllDir ??= DefaultDllDir();
        if (dllDir == null || !File.Exists(Path.Combine(dllDir, "SVBONYDLL.dll")))
        {
            Console.Error.WriteLine($"SVBONYDLL.dll が見つかりません（--dll-dir で指定）: {dllDir}");
            return 2;
        }
        dllDir = Path.GetFullPath(dllDir);
        NativeLibrary.SetDllImportResolver(typeof(GuideCamera).Assembly, (name, asm, path) =>
            name == "SVBONYDLL.dll" ? NativeLibrary.Load(Path.Combine(dllDir, name)) : IntPtr.Zero);

        try
        {
            Console.WriteLine($"DLL: {Path.Combine(dllDir, "SVBONYDLL.dll")}  API 版 {GuideCamera.ApiVersion}");
            foreach (var d in sdkDirs) GuideCamera.AddSdkSearchDir(d);
            switch (pos.Count > 0 ? pos[0] : "")
            {
                case "list": return List();
                case "windows": return Windows();
                case "run":
                    if (pos.Count < 2) { Console.Error.WriteLine("run <カメラID>"); return 2; }
                    return Run(pos[1], opt);
                case "detect":
                    if (pos.Count < 2) { Console.Error.WriteLine("detect <ID>"); return 2; }
                    return Detect(pos[1], opt);
                case "autocenter": return AutoCenterTest.Run(opt);
                case "stress":
                    if (pos.Count < 2) { Console.Error.WriteLine("stress <カメラID>"); return 2; }
                    return Stress(pos[1], D(opt, "--seconds", 5));
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("エラー: " + ex.Message);
            return 1;
        }
        finally
        {
            GuideCamera.Shutdown();
        }
    }

    private static string DefaultDllDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SynScanControl.sln"))) dir = dir.Parent;
        return dir == null ? null : Path.Combine(dir.FullName, "SynScanControl", "bin", "Release");
    }

    private static int Windows()
    {
        var list = GuideCamera.EnumerateWindows();
        Console.WriteLine($"ウィンドウ {list.Count} 件");
        foreach (var w in list) Console.WriteLine($"  {w.Id,-14} {w.Width,5}x{w.Height,-5} {w.Process,-24} {w.Title}");
        return 0;
    }

    private static int List()
    {
        var cams = GuideCamera.Enumerate();
        Console.WriteLine("SDK:");
        foreach (var p in GuideCamera.Providers()) Console.WriteLine("  " + p);
        Console.WriteLine("カメラ:");
        if (cams.Count == 0) Console.WriteLine("  (なし)");
        foreach (var c in cams) Console.WriteLine($"  {c.Id,-40} {c}");
        return 0;
    }

    private static int Run(string id, Dictionary<string, string> opt)
    {
        double seconds = D(opt, "--seconds", 10);
        double readFps = D(opt, "--read-fps", 0);

        // gc_Open は ID のメーカーだけを読み込み・走査する（他社の SDK には触れない）
        using var cam = new GuideCamera(id);
        var caps = cam.Caps;
        Console.WriteLine($"開いた: {id}  {cam.Model}  最大 {caps.maxWidth}x{caps.maxHeight}  " +
            $"カラー {(caps.isColor != 0 ? ((GcBayer)caps.bayer).ToString() : "なし")}  bin≤{caps.maxBin}  画素 {caps.pixelSizeUm} µm");

        foreach (GcControl c in Enum.GetValues(typeof(GcControl)))
            if (cam.TryGetControlCaps(c, out var cc))
                Console.WriteLine($"  {c,-10} {cc.minValue} 〜 {cc.maxValue}（step {cc.step}）現在 {cc.value}");

        if (opt.TryGetValue("--roi", out var roiText))
        {
            var p = roiText.Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            if (p.Length != 5) throw new ArgumentException("--roi x,y,w,h,bin");
            cam.SetRoi(p[0], p[1], p[2], p[3], p[4]);
        }
        if (opt.ContainsKey("--exp")) cam.SetControl(GcControl.ExposureUs, D(opt, "--exp", 0));
        if (opt.ContainsKey("--gain")) cam.SetControl(GcControl.Gain, D(opt, "--gain", 0));
        if (opt.ContainsKey("--usb")) cam.SetControl(GcControl.UsbTraffic, D(opt, "--usb", 0));
        if (opt.ContainsKey("--speed")) cam.SetControl(GcControl.Speed, D(opt, "--speed", 0));
        if (opt.ContainsKey("--fps-limit")) cam.SetFpsLimit(D(opt, "--fps-limit", 0));
        if (opt.ContainsKey("--play-speed")) cam.SetControl(GcControl.PlaySpeed, D(opt, "--play-speed", 1));
        if (opt.TryGetValue("--record", out var recPath)) cam.StartRecord(Path.GetFullPath(recPath));
        cam.GetRoi(out int rx, out int ry, out int rw, out int rh, out int rb);
        Console.WriteLine($"ROI: {rx},{ry} {rw}x{rh} bin{rb}  露出 {Safe(() => cam.GetControl(GcControl.ExposureUs))} µs");

        var proc = Process.GetCurrentProcess();
        var cpu0 = proc.TotalProcessorTime;
        var sw = Stopwatch.StartNew();
        cam.Start();

        byte[] buf = null;
        GcFrameInfo last = default;
        long lastNo = 0, got = 0;
        double latSum = 0, latMax = 0;
        double nextReport = 1000, nextRead = 0;
        var cpuPrev = cpu0; double tPrev = 0;
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            if (readFps > 0)
            {
                double now = sw.Elapsed.TotalMilliseconds;
                if (now < nextRead) { Thread.Sleep(Math.Max(1, (int)(nextRead - now))); continue; }
                nextRead = Math.Max(nextRead + 1000.0 / readFps, now);
            }
            if (cam.GetFrame(ref buf, out var info, lastNo, 200))
            {
                // 取得完了から読み出しまでの遅延（本アプリ内の遅延）
                double lat = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency - info.qpcMs;
                latSum += lat; latMax = Math.Max(latMax, lat); got++;
                lastNo = info.frameNo;
                last = info;
            }
            double t = sw.Elapsed.TotalMilliseconds;
            if (t >= nextReport)
            {
                var st = cam.GetStats();
                proc.Refresh();
                var cpu = proc.TotalProcessorTime;
                double cpuPct = (cpu - cpuPrev).TotalMilliseconds / (t - tPrev) / Environment.ProcessorCount * 100;
                cpuPrev = cpu; tPrev = t;
                var (bx, by, bv) = Brightest(buf, last);
                Console.WriteLine($"{t / 1000,5:0.0}s 取得 {st.fps,5:0.0} fps  取得数 {st.framesCaptured}  読出 {st.framesRead}  " +
                    $"上書き {st.framesSkipped}  SDK落ち {st.sdkDropped}  エラー {st.errors}  SDK {st.avgSdkMs:0.0} ms  " +
                    $"遅延 平均 {(got > 0 ? latSum / got : 0):0.00} 最大 {latMax:0.00} ms  CPU {cpuPct:0.0}%  " +
                    $"{last.width}x{last.height} 最大輝度 {bv} @({bx},{by})");
                latSum = 0; latMax = 0; got = 0;
                nextReport += 1000;
            }
        }
        cam.Stop();
        if (recPath != null)
        {
            cam.StopRecord();
            var rs = cam.GetStats();
            Console.WriteLine($"録画: {rs.framesRecorded} 枚、落ち {rs.recordDropped} → {Path.GetFullPath(recPath)}");
        }
        var total = cam.GetStats();
        if (cam.IsWindowSource) Console.WriteLine($"ウィンドウの大きさ: {total.sourceWidth}x{total.sourceHeight}");
        double cpuAll = (proc.TotalProcessorTime - cpu0).TotalMilliseconds / sw.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100;
        Console.WriteLine($"合計: 取得 {total.framesCaptured}、読出 {total.framesRead}、上書き {total.framesSkipped}、" +
            $"SDK落ち {total.sdkDropped}、エラー {total.errors}、CPU 平均 {cpuAll:0.0}%（論理 {Environment.ProcessorCount} コア換算）");

        if (opt.TryGetValue("--save", out var save) && buf != null && last.width > 0)
        {
            using var fs = File.Create(save);
            var header = System.Text.Encoding.ASCII.GetBytes($"P5\n{last.width} {last.height}\n255\n");
            fs.Write(header, 0, header.Length);
            fs.Write(buf, 0, last.width * last.height);
            Console.WriteLine($"保存: {Path.GetFullPath(save)}（frame {last.frameNo}、{last.Utc:HH:mm:ss.fff} UTC）");
        }
        return 0;
    }

    /// <summary>
    /// 取得中に別スレッドから ROI・露出・fps 上限・停止/再開を変え続け、
    /// 読み出したフレームのサイズが常に正しく、エラーや停止が起きないことを確かめる。
    /// </summary>
    private static int Stress(string id, double seconds)
    {
        using var cam = new GuideCamera(id);
        bool hasExposure = cam.TryGetControlCaps(GcControl.ExposureUs, out _); // ウィンドウ / SER には無い
        cam.Start();
        var rois = new[] { (0, 0, 640, 480, 1), (100, 50, 320, 240, 1), (0, 0, 0, 0, 2), (0, 0, 0, 0, 1) };
        int changes = 0, bad = 0;
        long frames = 0;
        var stop = false;
        var changer = new Thread(() =>
        {
            var rnd = new Random(1);
            while (!Volatile.Read(ref stop))
            {
                var r = rois[rnd.Next(rois.Length)];
                cam.SetRoi(r.Item1, r.Item2, r.Item3, r.Item4, r.Item5);
                if (hasExposure) cam.SetControl(GcControl.ExposureUs, 2000 + rnd.Next(20000));
                cam.SetFpsLimit(rnd.Next(3) == 0 ? 0 : 20 + rnd.Next(60));
                if (rnd.Next(10) == 0) { cam.Stop(); cam.Start(); }
                // 検出（Phase 3）の切り替えと追跡のやり直しも混ぜる
                int dm = rnd.Next(4);
                if (dm < 3) cam.SetDetect(GuideCamera.DefaultDetectParams((GcDetectMode)dm));
                else cam.ResetDetect();
                Interlocked.Increment(ref changes);
                Thread.Sleep(50 + rnd.Next(100));
            }
        });
        changer.Start();
        byte[] buf = null;
        long lastNo = 0;
        var sw = Stopwatch.StartNew();
        long dets = 0, badDets = 0;
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            if (!cam.GetFrame(ref buf, out var f, lastNo, 300)) continue;
            frames++;
            if (f.frameNo <= lastNo || f.bytes != f.width * f.height || f.width <= 0) bad++;
            lastNo = f.frameNo;
            if (cam.GetDetection(out var d, f.frameNo - 1, 0))
            {
                dets++;
                // 結果の座標はそのフレームの内側にあること（ROI 変更の前後で食い違わないこと）
                if (d.frameNo < f.frameNo || (d.area > 0 && (d.x < 0 || d.y < 0 || d.x > d.frameWidth || d.y > d.frameHeight))) badDets++;
            }
        }
        Volatile.Write(ref stop, true);
        changer.Join();
        var st = cam.GetStats();
        cam.Stop();
        Console.WriteLine($"stress: 設定変更 {changes} 回、読出 {frames}、不正フレーム {bad}、取得エラー {st.errors}、検出結果 {dets}（不正 {badDets}）");
        return bad == 0 && badDets == 0 && st.errors == 0 && frames > 0 ? 0 : 1;
    }

    /// <summary>
    /// 取得スレッドでの検出（Phase 3）を動かし、1 秒ごとに検出の内訳と処理時間を表示する。
    /// SER では --once で 1 周（先頭から最後まで）だけ処理して止める。--csv で全フレームの結果を書き出す。
    /// </summary>
    private static int Detect(string id, Dictionary<string, string> opt)
    {
        double seconds = D(opt, "--seconds", 10);
        string modeText = opt.TryGetValue("--mode", out var m) ? m.ToLowerInvariant() : "point";
        var mode = modeText switch
        {
            "point" or "guide" => GcDetectMode.Point,
            "extended" or "main" => GcDetectMode.Extended,
            _ => throw new ArgumentException("--mode point|extended"),
        };
        var p = GuideCamera.DefaultDetectParams(mode);
        if (opt.TryGetValue("--p", out var ptext)) p = p.With(ptext);

        using var cam = new GuideCamera(id);
        if (opt.TryGetValue("--roi", out var roiText))
        {
            var r = roiText.Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            if (r.Length != 5) throw new ArgumentException("--roi x,y,w,h,bin");
            cam.SetRoi(r[0], r[1], r[2], r[3], r[4]);
        }
        if (opt.ContainsKey("--fps-limit")) cam.SetFpsLimit(D(opt, "--fps-limit", 0));
        if (opt.ContainsKey("--play-speed")) cam.SetControl(GcControl.PlaySpeed, D(opt, "--play-speed", 1));
        long onceFrames = 0;
        if (opt.ContainsKey("--once"))
        {
            if (!cam.IsSerFile) throw new ArgumentException("--once は SER のときだけ使えます");
            onceFrames = SerFrameCount(id.Substring(4));
            seconds = double.MaxValue;
        }
        double[] aim = null;
        if (opt.TryGetValue("--aim", out var aimText))
            aim = aimText.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();

        cam.GetRoi(out int rx, out int ry, out int rw, out int rh, out int rb);
        Console.WriteLine($"開いた: {id}  ROI {rx},{ry} {rw}x{rh} bin{rb}  方式 {mode}" + (onceFrames > 0 ? $"  1 周 {onceFrames} フレーム" : ""));
        Console.WriteLine("検出設定: " + DescribeParams(p));

        StreamWriter csv = null;
        if (opt.TryGetValue("--csv", out var csvPath))
        {
            csv = new StreamWriter(csvPath, false, new System.Text.UTF8Encoding(true));
            csv.WriteLine(GcDetection.CsvHeader);
        }

        cam.SetDetect(p);
        var proc = Process.GetCurrentProcess();
        var cpu0 = proc.TotalProcessorTime;
        var sw = Stopwatch.StartNew();
        cam.Start();

        long lastNo = 0, missedResults = 0;
        int[] cnt = new int[3], tot = new int[3];
        var procTimes = new List<double>();
        double secProcSum = 0, secProcMax = 0, secConf = 0; int secN = 0;
        double nextReport = 1000;
        GcDetection lastDet = default;
        var cpuPrev = cpu0; double tPrev = 0;
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            if (cam.GetDetection(out var d, lastNo, 200))
            {
                if (onceFrames > 0 && d.frameNo > onceFrames) break;
                if (lastNo > 0 && d.frameNo > lastNo + 1) missedResults += d.frameNo - lastNo - 1;
                lastNo = d.frameNo;
                lastDet = d;
                int s = Math.Max(0, Math.Min(2, d.status));
                cnt[s]++; tot[s]++;
                procTimes.Add(d.procMs);
                secProcSum += d.procMs; secProcMax = Math.Max(secProcMax, d.procMs); secN++;
                if (d.Status == GcDetStatus.Ok) secConf += d.confidence;
                csv?.WriteLine(d.ToCsv(aim?[0], aim?[1]));
                if (onceFrames > 0 && d.frameNo >= onceFrames) break;
            }
            double t = sw.Elapsed.TotalMilliseconds;
            if (t >= nextReport)
            {
                proc.Refresh();
                var cpu = proc.TotalProcessorTime;
                double cpuPct = (cpu - cpuPrev).TotalMilliseconds / (t - tPrev) / Environment.ProcessorCount * 100;
                cpuPrev = cpu; tPrev = t;
                var ld = lastDet;
                Console.WriteLine($"{t / 1000,5:0.0}s 結果 {secN,3}  OK {cnt[1],3}  低 {cnt[2],3}  なし {cnt[0],3}  " +
                    $"信頼度 {(cnt[1] > 0 ? secConf / cnt[1] : 0):0.00}  処理 平均 {(secN > 0 ? secProcSum / secN : 0):0.00} 最大 {secProcMax:0.00} ms  " +
                    $"CPU {cpuPct:0.0}%  最後 #{ld.frameNo} {ld.Status} ({ld.x:0.0},{ld.y:0.0}) 面積 {ld.area} 候補 {ld.candidates} " +
                    $"{(ld.searchFull != 0 ? "全" : "窓")} {GcDetection.FlagText(ld.Flags)}");
                Array.Clear(cnt, 0, 3);
                secProcSum = 0; secProcMax = 0; secConf = 0; secN = 0;
                nextReport += 1000;
            }
        }
        cam.Stop();
        csv?.Dispose();
        double cpuAll = (proc.TotalProcessorTime - cpu0).TotalMilliseconds / sw.Elapsed.TotalMilliseconds / Environment.ProcessorCount * 100;
        int all = tot[0] + tot[1] + tot[2];
        procTimes.Sort();
        double P(double q) => procTimes.Count == 0 ? 0 : procTimes[Math.Min(procTimes.Count - 1, (int)(q * procTimes.Count))];
        Console.WriteLine($"合計: 結果 {all}（取りこぼし {missedResults}）  OK {tot[1]}（{(all > 0 ? 100.0 * tot[1] / all : 0):0.0}%）  " +
            $"低 {tot[2]}  なし {tot[0]}");
        Console.WriteLine($"処理時間: 平均 {(procTimes.Count > 0 ? procTimes.Average() : 0):0.000} ms  中央 {P(0.5):0.000}  " +
            $"99% {P(0.99):0.000}  最大 {(procTimes.Count > 0 ? procTimes[^1] : 0):0.000} ms  CPU 平均 {cpuAll:0.0}%");
        if (csvPath != null) Console.WriteLine($"CSV: {Path.GetFullPath(csvPath)}");
        return 0;
    }

    private static string DescribeParams(GcDetectParams p) =>
        string.Join(" ", typeof(GcDetectParams).GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Select(f => $"{f.Name}={Convert.ToString(f.GetValue(p), CultureInfo.InvariantCulture)}"));

    private static long SerFrameCount(string path)
    {
        using var fs = File.OpenRead(path);
        var h = new byte[178];
        if (fs.Read(h, 0, h.Length) != h.Length) throw new IOException("SER のヘッダーが読めません");
        return BitConverter.ToInt32(h, 38);
    }

    private static (int x, int y, int v) Brightest(byte[] buf, GcFrameInfo f)
    {
        if (buf == null || f.width <= 0) return (0, 0, 0);
        int best = -1, bi = 0, n = f.width * f.height;
        for (int i = 0; i < n; i++) if (buf[i] > best) { best = buf[i]; bi = i; }
        return (bi % f.width, bi / f.width, best);
    }

    private static string Safe(Func<double> f)
    {
        try { return f().ToString(CultureInfo.InvariantCulture); } catch { return "-"; }
    }

    internal static double D(Dictionary<string, string> o, string k, double def) =>
        o.TryGetValue(k, out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : def;
}
