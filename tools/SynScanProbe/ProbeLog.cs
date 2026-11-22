using System.Globalization;
using System.Text;

namespace SynScanProbe;

/// <summary>
/// 送受信の記録。画面表示と CSV 出力を同時に行う（スレッドセーフ）。
/// CSV 列: utc, local, kind, rtt_ms, peer, text
/// </summary>
public sealed class ProbeLog : IDisposable
{
    private readonly object _lock = new();
    private StreamWriter? _csv;

    public string? Path { get; }

    public ProbeLog(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        Path = System.IO.Path.GetFullPath(path);
        var dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // Excel で開けるよう BOM 付き UTF-8
        _csv = new StreamWriter(Path, append: false, new UTF8Encoding(true)) { AutoFlush = true };
        _csv.WriteLine("utc,local,kind,rtt_ms,peer,text");
    }

    public void Write(string kind, string text, double? rttMs = null, string peer = "")
    {
        var now = DateTime.UtcNow;
        var local = now.ToLocalTime();
        var rtt = rttMs.HasValue ? rttMs.Value.ToString("0.0", CultureInfo.InvariantCulture) : "";
        lock (_lock)
        {
            var color = kind switch
            {
                "TX" or "C2S" => ConsoleColor.Cyan,
                "RX" or "S2C" => ConsoleColor.Green,
                "WARN" => ConsoleColor.Yellow,
                "ERR" => ConsoleColor.Red,
                "STOP" => ConsoleColor.Magenta,
                _ => ConsoleColor.Gray,
            };
            var prev = Console.ForegroundColor;
            Console.ForegroundColor = color;
            var rttText = rttMs.HasValue ? $" ({rtt} ms)" : "";
            var peerText = string.IsNullOrEmpty(peer) ? "" : $" [{peer}]";
            Console.WriteLine($"{local:HH:mm:ss.fff} {kind,-4}{peerText} {text}{rttText}");
            Console.ForegroundColor = prev;

            _csv?.WriteLine(string.Join(",",
                now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                local.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                kind, rtt, Csv(peer), Csv(text)));
        }
    }

    public void Info(string text) => Write("INFO", text);
    public void Warn(string text) => Write("WARN", text);
    public void Error(string text) => Write("ERR", text);

    private static string Csv(string s) =>
        s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public void Dispose()
    {
        lock (_lock) { _csv?.Dispose(); _csv = null; }
    }
}
