using System.Globalization;
using System.Runtime.InteropServices;

namespace SynScanProbe;

/// <summary>
/// MoveAxis の安全管理。
/// ・rate の上限チェック
/// ・動かしている軸の記録と、指定時間後の自動停止
/// ・終了時（quit / Ctrl+C / ウィンドウを閉じる / ログオフ）に、動かした軸だけ rate 0 を送る
/// 動かしていない軸には rate 0 を送らない（rate 0 自体が衛星追尾に影響するかは V-1 の確認対象のため）。
/// </summary>
public sealed class MotionGuard : IDisposable
{
    private readonly SynScanClient _client;
    private readonly ProbeLog _log;
    private readonly object _lock = new();
    private readonly bool[] _moving = new bool[2];
    private readonly Timer?[] _timers = new Timer?[2];
    private readonly ConsoleCtrlHandler _handler;
    private readonly object _shutdownLock = new();
    private bool _shutdownDone;

    public double MaxRate { get; }
    public double DefaultMoveTimeoutSec { get; }

    public MotionGuard(SynScanClient client, ProbeLog log, double maxRate, double moveTimeoutSec)
    {
        _client = client;
        _log = log;
        MaxRate = maxRate;
        DefaultMoveTimeoutSec = moveTimeoutSec;
        _handler = OnConsoleCtrl; // GC されないようフィールドに保持
        SetConsoleCtrlHandler(_handler, true);
    }

    public static string MoveAxisCommand(int axis, double rate) =>
        "MoveAxis," + axis.ToString(CultureInfo.InvariantCulture) + "," +
        rate.ToString("0.######", CultureInfo.InvariantCulture);

    public bool Validate(int axis, double rate)
    {
        if (axis is not (0 or 1)) { _log.Error("axis は 0（主軸）か 1（副軸）"); return false; }
        if (double.IsNaN(rate) || Math.Abs(rate) > MaxRate)
        {
            _log.Error($"|rate| が上限 {MaxRate} deg/s を超えています（--max-rate で変更可）");
            return false;
        }
        return true;
    }

    /// <summary>MoveAxis を送る。rate≠0 なら timeoutSec 後に自動で rate 0 を送る（0 以下で無効）。</summary>
    public string? Move(int axis, double rate, double? timeoutSec = null)
    {
        if (!Validate(axis, rate)) return null;
        lock (_lock)
        {
            _timers[axis]?.Dispose();
            _timers[axis] = null;
            _moving[axis] = rate != 0;
        }
        var resp = _client.Request(MoveAxisCommand(axis, rate));
        if (rate != 0)
        {
            var sec = timeoutSec ?? DefaultMoveTimeoutSec;
            if (sec > 0)
            {
                lock (_lock)
                {
                    _timers[axis] = new Timer(_ =>
                    {
                        _log.Write("STOP", $"自動停止（{sec} 秒経過） axis {axis}");
                        Move(axis, 0);
                    }, null, TimeSpan.FromSeconds(sec), Timeout.InfiniteTimeSpan);
                }
            }
        }
        return resp;
    }

    /// <summary>外部から送られた生の MoveAxis コマンドを状態に反映する。</summary>
    public void NoteRaw(string cmd)
    {
        var f = cmd.Split(',');
        if (f.Length >= 3 && f[0].Trim().Equals("MoveAxis", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(f[1], out var axis) && axis is 0 or 1
            && double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var rate))
        {
            lock (_lock) { _moving[axis] = rate != 0; }
        }
    }

    public bool AnyMoving
    {
        get { lock (_lock) { return _moving[0] || _moving[1]; } }
    }

    /// <summary>両軸に rate 0 を送る（明示的な stop コマンド用）。</summary>
    public void StopBoth()
    {
        for (int axis = 0; axis < 2; axis++) StopWithRetry(axis);
    }

    /// <summary>動かした軸だけ rate 0 を送る（終了時用）。</summary>
    public void StopMovedAxes(string reason)
    {
        // 終了処理が並行して呼ばれたとき（Ctrl+C と入力終了など）は、先の停止が終わるまで待つ
        lock (_shutdownLock)
        {
            if (_shutdownDone) return;
            _shutdownDone = true;
            bool[] moving;
            lock (_lock) { moving = (bool[])_moving.Clone(); }
            if (!moving[0] && !moving[1]) return;
            _log.Write("STOP", $"{reason}: 動作中の軸を停止します");
            for (int axis = 0; axis < 2; axis++)
                if (moving[axis]) StopWithRetry(axis);
        }
    }

    private void StopWithRetry(int axis)
    {
        lock (_lock)
        {
            _timers[axis]?.Dispose();
            _timers[axis] = null;
        }
        // UDP は届かないことがあるので、Ok が返るまで最大 3 回送る
        for (int i = 0; i < 3; i++)
        {
            var resp = _client.Request(MoveAxisCommand(axis, 0));
            if (resp != null && resp.StartsWith("Ok", StringComparison.OrdinalIgnoreCase))
            {
                lock (_lock) { _moving[axis] = false; }
                return;
            }
        }
        _log.Error($"axis {axis} の停止を確認できません。SynScan Pro 側で停止してください");
    }

    // ---- コンソール制御イベント（Ctrl+C、閉じるボタン、ログオフ、シャットダウン） ----

    private delegate bool ConsoleCtrlHandler(int ctrlType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(ConsoleCtrlHandler handler, bool add);

    private bool OnConsoleCtrl(int ctrlType)
    {
        var name = ctrlType switch
        {
            0 => "Ctrl+C",
            1 => "Ctrl+Break",
            2 => "ウィンドウを閉じる",
            5 => "ログオフ",
            6 => "シャットダウン",
            _ => $"制御イベント {ctrlType}",
        };
        StopMovedAxes(name);
        _log.Info($"{name} で終了します");
        _log.Dispose();
        Environment.Exit(130);
        return true;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var t in _timers) t?.Dispose();
        }
        SetConsoleCtrlHandler(_handler, false);
    }
}
