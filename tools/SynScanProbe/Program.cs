using System.Diagnostics;
using System.Globalization;
using System.Net;

namespace SynScanProbe;

/// <summary>
/// SynScan Pro 試験ツール（Phase 0、検証項目 V-1〜V-6）。
/// 使い方は docs/TEST_V1_MOVEAXIS.md と `help` コマンドを参照。
/// </summary>
internal static class Program
{
    private const string Usage = """
        SynScanProbe — SynScan Pro (SynScan App Protocol) 試験ツール

        対話モード:
          SynScanProbe [オプション]
        中継モード（SatelliteTracker ⇔ SynScan Pro の通信を記録）:
          SynScanProbe relay [--listen 11882] [--listen-host 127.0.0.1] [オプション]
        TCP 中継モード（SatelliteTracker は SynScan Pro の TCP 11882 番に接続する）:
          SynScanProbe relay --tcp [--listen 11883] [--port 11882] [オプション]

        オプション:
          --host <addr>        SynScan Pro のアドレス（既定 127.0.0.1）
          --port <n>           SynScan Pro のポート（既定 11881）
          --timeout <ms>       応答待ち時間（既定 1000）
          --suffix <s>         コマンド末尾に付ける文字 none|cr|lf|crlf（既定 none）
          --max-rate <deg/s>   MoveAxis の |rate| 上限（既定 1.0）
          --move-timeout <s>   move の自動停止までの秒数。0 で無効（既定 5）
          --log <file.csv>     記録先（既定 logs\SynScanProbe_<日時>.csv）
          --no-log             CSV 記録をしない
          --exec "<c1>;<c2>"   コマンドを順に実行して終了
          --script <file>      ファイルの各行をコマンドとして実行して終了
        """;

    private const string Help = """
        コマンド（大文字小文字は区別しない）:
          ver                      ServerVersion
          radec                    RightAscensionDeclinationGet
          azalt                    AzimuthAltitudeGet
          tracking                 TrackingGet
          status                   TrackTrailPointsStatusGet（衛星追尾の状態）
          clock                    SWMountClockGet と PC の UTC を並べて表示（V-6）
          move <axis> <rate> [s]   MoveAxis。axis 0=主軸(Az/RA) 1=副軸(Alt/Dec)、rate は deg/s。
                                   s 秒後に自動で rate 0（既定 --move-timeout、0 で無効）
          pulse <axis> <rate> <ms> 位置取得 → MoveAxis → ms 後に rate 0 → 位置取得、差分を表示
          stop                     両軸に MoveAxis,<axis>,0 を送る
          watch <cmd> <ms> [回数]  読み取りコマンドを周期実行（Enter で中止）。例: watch azalt 200
          wait <ms>                待つ（スクリプト用）
          raw <text>               任意の文字列をそのまま送る（読み取り系と MoveAxis のみ）
          raw! <text>              任意の文字列を確認なしで送る（GOTO 等。通常は使わない）
          note <text>              ログにメモを残す（例: note 追尾開始）
          help / quit
        終了時（quit、Ctrl+C、ウィンドウを閉じる）は、動かした軸にだけ rate 0 を送ります。
        """;

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ver"] = "ServerVersion",
        ["radec"] = "RightAscensionDeclinationGet",
        ["azalt"] = "AzimuthAltitudeGet",
        ["tracking"] = "TrackingGet",
        ["status"] = "TrackTrailPointsStatusGet",
        ["clock"] = "SWMountClockGet",
    };

    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Options opt;
        try { opt = Options.Parse(args); }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine(Usage);
            return 2;
        }
        if (opt.ShowUsage) { Console.WriteLine(Usage); return 0; }

        using var log = new ProbeLog(opt.NoLog ? null : opt.LogPath);
        if (log.Path != null) log.Info($"記録先: {log.Path}");

        return opt.Mode == "relay" ? RunRelay(opt, log) : RunProbe(opt, log);
    }

    // ---------------- 中継モード ----------------

    private static int RunRelay(Options opt, ProbeLog log)
    {
        var server = new IPEndPoint(Resolve(opt.Host), opt.Port ?? (opt.Tcp ? 11882 : 11881));
        var listen = new IPEndPoint(Resolve(opt.ListenHost), opt.ListenPort ?? (opt.Tcp ? 11883 : 11882));
        if (listen.Equals(server))
        {
            log.Error("中継の待ち受けと SynScan Pro が同じアドレス・ポートです");
            return 2;
        }
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        if (opt.Tcp) new TcpRelay(listen, server, log).Run(cts.Token);
        else new UdpRelay(listen, server, log).Run(cts.Token);
        log.Info("中継終了");
        return 0;
    }

    // ---------------- 対話モード ----------------

    private static int RunProbe(Options opt, ProbeLog log)
    {
        using var client = new SynScanClient(opt.Host, opt.Port ?? 11881, opt.TimeoutMs, opt.Suffix, log);
        using var guard = new MotionGuard(client, log, opt.MaxRate, opt.MoveTimeoutSec);
        log.Info($"接続先 {client.Server}（UDP）、応答待ち {opt.TimeoutMs} ms、|rate| 上限 {opt.MaxRate} deg/s");

        IEnumerable<string> lines;
        bool interactive = false;
        if (opt.Exec != null) lines = opt.Exec.Split(';');
        else if (opt.Script != null) lines = File.ReadLines(opt.Script);
        else
        {
            interactive = true;
            Console.WriteLine("help でコマンド一覧。");
            lines = ReadConsoleLines();
            if (client.Request("ServerVersion") == null)
                log.Warn("SynScan Pro から応答がありません。起動・接続・ポート番号を確認してください");
        }

        int rc = 0;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (!interactive) log.Info($"> {line}");
            try
            {
                if (!Execute(line, client, guard, log)) break;
            }
            catch (Exception ex)
            {
                log.Error(ex.Message);
                rc = 1;
            }
        }

        guard.StopMovedAxes("終了");
        return rc;
    }

    private static IEnumerable<string> ReadConsoleLines()
    {
        while (true)
        {
            Console.Write("> ");
            var s = Console.ReadLine();
            if (s == null) yield break;
            yield return s;
        }
    }

    /// <returns>false なら終了</returns>
    private static bool Execute(string line, SynScanClient client, MotionGuard guard, ProbeLog log)
    {
        var sp = line.IndexOf(' ');
        var cmd = (sp < 0 ? line : line[..sp]).ToLowerInvariant();
        var rest = sp < 0 ? "" : line[(sp + 1)..].Trim();
        var a = rest.Length == 0 ? Array.Empty<string>() : rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        switch (cmd)
        {
            case "quit" or "exit" or "q":
                return false;
            case "help" or "?":
                Console.WriteLine(Help);
                return true;
            case "clock":
                Clock(client, log);
                return true;
            case "move":
                if (a.Length is < 2 or > 3) throw new ArgumentException("move <axis> <rate> [秒]");
                guard.Move(Int(a[0]), Dbl(a[1]), a.Length == 3 ? Dbl(a[2]) : null);
                return true;
            case "pulse":
                if (a.Length != 3) throw new ArgumentException("pulse <axis> <rate> <ms>");
                Pulse(Int(a[0]), Dbl(a[1]), Int(a[2]), client, guard, log);
                return true;
            case "stop":
                guard.StopBoth();
                return true;
            case "watch":
                if (a.Length is < 2 or > 3) throw new ArgumentException("watch <cmd> <ms> [回数]");
                Watch(a[0], Int(a[1]), a.Length == 3 ? Int(a[2]) : int.MaxValue, client, log);
                return true;
            case "wait":
                if (a.Length != 1) throw new ArgumentException("wait <ms>");
                Thread.Sleep(Int(a[0]));
                return true;
            case "note":
                log.Write("NOTE", rest);
                return true;
            case "raw":
                SendRaw(rest, allowAny: false, client, guard, log);
                return true;
            case "raw!":
                SendRaw(rest, allowAny: true, client, guard, log);
                return true;
        }

        if (Aliases.TryGetValue(cmd, out var full))
        {
            client.Request(full);
            return true;
        }
        log.Error($"不明なコマンド: {cmd}（help で一覧。任意の文字列は raw <text>）");
        return true;
    }

    private static bool IsReadOnly(string name) =>
        name.EndsWith("Get", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("ServerVersion", StringComparison.OrdinalIgnoreCase);

    private static void SendRaw(string text, bool allowAny, SynScanClient client, MotionGuard guard, ProbeLog log)
    {
        if (text.Length == 0) throw new ArgumentException("raw <text>");
        var name = SynScanClient.CommandName(text);
        if (name.Equals("MoveAxis", StringComparison.OrdinalIgnoreCase))
        {
            var f = text.Split(',');
            if (f.Length != 3) throw new ArgumentException("MoveAxis,<axis>,<rate>");
            guard.Move(Int(f[1]), Dbl(f[2]));
            return;
        }
        if (!allowAny && !IsReadOnly(name))
        {
            log.Error($"{name} は読み取り系ではありません。送るなら raw! を使ってください（動作制御は SatelliteTracker / SynScan Pro 側で行うのが原則）");
            return;
        }
        client.Request(text);
    }

    private static void Clock(SynScanClient client, ProbeLog log)
    {
        var t0 = DateTime.UtcNow;
        var resp = client.Request("SWMountClockGet");
        var t1 = DateTime.UtcNow;
        var mid = t0 + TimeSpan.FromTicks((t1 - t0).Ticks / 2);
        log.Info($"PC UTC（送受信の中間）{mid:yyyy-MM-dd HH:mm:ss.fff}  往復 {(t1 - t0).TotalMilliseconds:0} ms  応答 {resp ?? "(なし)"}");
    }

    private static void Watch(string what, int intervalMs, int count, SynScanClient client, ProbeLog log)
    {
        var full = Aliases.TryGetValue(what, out var f) ? f : what;
        if (!IsReadOnly(SynScanClient.CommandName(full)))
            throw new ArgumentException("watch は読み取り系コマンドだけです");
        if (intervalMs < 50) throw new ArgumentException("周期は 50 ms 以上");
        log.Info($"watch {full} 周期 {intervalMs} ms（Enter で中止）");
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < count; i++)
        {
            if (!Console.IsInputRedirected && Console.KeyAvailable)
            {
                while (Console.KeyAvailable) Console.ReadKey(true);
                break;
            }
            var next = (i + 1) * (long)intervalMs;
            client.Request(full, Math.Min(client.TimeoutMs, intervalMs * 4));
            var left = next - sw.ElapsedMilliseconds;
            if (left > 0) Thread.Sleep((int)left);
        }
        log.Info("watch 終了");
    }

    private static void Pulse(int axis, double rate, int ms, SynScanClient client, MotionGuard guard, ProbeLog log)
    {
        if (!guard.Validate(axis, rate)) return;
        if (ms is < 10 or > 30000) throw new ArgumentException("ms は 10〜30000");

        var az0 = SynScanClient.ParseValues(client.Request("AzimuthAltitudeGet"));
        var rd0 = SynScanClient.ParseValues(client.Request("RightAscensionDeclinationGet"));

        // 自動停止はパルス長 + 2 秒の保険として設定
        var sw = Stopwatch.StartNew();
        guard.Move(axis, rate, ms / 1000.0 + 2.0);
        var tStart = sw.Elapsed.TotalMilliseconds;
        var target = tStart + ms;
        while (sw.Elapsed.TotalMilliseconds < target - 15) Thread.Sleep(5);
        while (sw.Elapsed.TotalMilliseconds < target) Thread.SpinWait(100);
        var tStop = sw.Elapsed.TotalMilliseconds;
        guard.Move(axis, 0);

        Thread.Sleep(500);
        var az1 = SynScanClient.ParseValues(client.Request("AzimuthAltitudeGet"));
        var rd1 = SynScanClient.ParseValues(client.Request("RightAscensionDeclinationGet"));

        var actual = tStop - tStart;
        var expect = rate * actual / 1000.0 * 60.0;
        log.Info($"pulse axis {axis} rate {rate} deg/s: 開始→停止の送信間隔 {actual:0.0} ms、指令上の移動量 {expect:0.00} 分角");
        if (az0 is { Length: >= 2 } && az1 is { Length: >= 2 })
            log.Info($"  ΔAz {Wrap180(az1[0] - az0[0]) * 60:0.00} 分角  ΔAlt {(az1[1] - az0[1]) * 60:0.00} 分角（前後 0.5 秒の取得を含む）");
        if (rd0 is { Length: >= 2 } && rd1 is { Length: >= 2 })
            log.Info($"  ΔRA {Wrap180((rd1[0] - rd0[0]) * 15) * 60:0.00} 分角  ΔDec {(rd1[1] - rd0[1]) * 60:0.00} 分角");
    }

    private static double Wrap180(double d)
    {
        d %= 360.0;
        if (d > 180) d -= 360;
        if (d < -180) d += 360;
        return d;
    }

    private static int Int(string s) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v : throw new ArgumentException($"整数ではありません: {s}");

    private static double Dbl(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v : throw new ArgumentException($"数値ではありません: {s}");

    private static IPAddress Resolve(string host) =>
        IPAddress.TryParse(host, out var ip) ? ip : Dns.GetHostAddresses(host)[0];

    // ---------------- 引数 ----------------

    private sealed class Options
    {
        public string Mode = "probe";
        public string Host = "127.0.0.1";
        public int? Port;
        public bool Tcp;
        public int TimeoutMs = 1000;
        public string Suffix = "";
        public double MaxRate = 1.0;
        public double MoveTimeoutSec = 5.0;
        public string LogPath = System.IO.Path.Combine("logs", $"SynScanProbe_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
        public bool NoLog;
        public string? Exec;
        public string? Script;
        public string ListenHost = "127.0.0.1";
        public int? ListenPort;
        public bool ShowUsage;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} に値がありません");
                switch (args[i].ToLowerInvariant())
                {
                    case "relay": o.Mode = "relay"; break;
                    case "--tcp": o.Tcp = true; break;
                    case "--host": o.Host = Next(); break;
                    case "--port": o.Port = Int(Next()); break;
                    case "--timeout": o.TimeoutMs = Int(Next()); break;
                    case "--suffix":
                        o.Suffix = Next().ToLowerInvariant() switch
                        {
                            "none" => "",
                            "cr" => "\r",
                            "lf" => "\n",
                            "crlf" => "\r\n",
                            var x => throw new ArgumentException($"--suffix が不正: {x}"),
                        };
                        break;
                    case "--max-rate": o.MaxRate = Dbl(Next()); break;
                    case "--move-timeout": o.MoveTimeoutSec = Dbl(Next()); break;
                    case "--log": o.LogPath = Next(); break;
                    case "--no-log": o.NoLog = true; break;
                    case "--exec": o.Exec = Next(); break;
                    case "--script": o.Script = Next(); break;
                    case "--listen": o.ListenPort = Int(Next()); break;
                    case "--listen-host": o.ListenHost = Next(); break;
                    case "-h" or "--help" or "/?": o.ShowUsage = true; break;
                    default: throw new ArgumentException($"不明な引数: {args[i]}");
                }
            }
            return o;
        }
    }
}
