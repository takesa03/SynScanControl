using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SynScanProbe;

/// <summary>
/// 中継で見た MoveAxis を軸ごとに集計する（UDP / TCP 中継で共用）。
/// 「rate≠0 を送ってから rate 0 を送るまで」の時間と指令上の移動量を `集計` 行に出す。
/// </summary>
public sealed class MoveAxisTally
{
    private readonly ProbeLog _log;
    private readonly object _lock = new();
    private readonly (long ticks, double rate)?[] _moveStart = new (long, double)?[2];

    public MoveAxisTally(ProbeLog log) => _log = log;

    public void Analyze(string text)
    {
        var f = text.Trim('\r', '\n', '\0', ' ').Split(',');
        if (f.Length < 3 || !f[0].Trim().Equals("MoveAxis", StringComparison.OrdinalIgnoreCase)) return;
        if (!int.TryParse(f[1], out var axis) || axis is not (0 or 1)) return;
        if (!double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var rate)) return;
        var now = Stopwatch.GetTimestamp();
        lock (_lock)
        {
            var start = _moveStart[axis];
            if (rate != 0)
            {
                if (start == null || start.Value.rate != rate) _moveStart[axis] = (now, rate);
            }
            else if (start != null)
            {
                var ms = Stopwatch.GetElapsedTime(start.Value.ticks, now).TotalMilliseconds;
                var deg = start.Value.rate * ms / 1000.0;
                _log.Info($"集計 axis {axis}: rate {start.Value.rate} deg/s を {ms:0} ms → 指令上の移動量 {deg * 60:0.00} 分角");
                _moveStart[axis] = null;
            }
        }
    }

    /// <summary>制御文字と非 ASCII を見える形にする（\r \n \0 以外は \xNN）。</summary>
    public static string Visible(byte[] data, int count)
    {
        var sb = new StringBuilder(count);
        for (int i = 0; i < count; i++)
        {
            var b = data[i];
            sb.Append(b switch
            {
                (byte)'\r' => "\\r",
                (byte)'\n' => "\\n",
                0 => "\\0",
                (byte)'\\' => "\\\\",
                < 0x20 or >= 0x7f => $"\\x{b:X2}",
                _ => ((char)b).ToString(),
            });
        }
        return sb.ToString();
    }
}
