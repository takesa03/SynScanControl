using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SynScanProbe;

/// <summary>
/// SynScan App Protocol の UDP クライアント。
/// 1 コマンド = 1 データグラム（ASCII、枠組みなし）。応答は受信スレッドで受け、
/// 応答 2 番目のフィールド（コマンド名）で送信済みコマンドと対応付けて往復時間を出す。
/// </summary>
public sealed class SynScanClient : IDisposable
{
    private sealed class Pending
    {
        public required string Name;
        public required long SentTicks;
        public readonly TaskCompletionSource<string> Tcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly UdpClient _udp;
    private readonly ProbeLog _log;
    private readonly string _suffix;
    private readonly List<Pending> _pending = new();
    private readonly object _lock = new();
    private readonly Thread _rxThread;
    private volatile bool _closing;

    public IPEndPoint Server { get; }
    public int TimeoutMs { get; }

    public SynScanClient(string host, int port, int timeoutMs, string suffix, ProbeLog log)
    {
        var addr = IPAddress.TryParse(host, out var ip) ? ip : Dns.GetHostAddresses(host)[0];
        Server = new IPEndPoint(addr, port);
        TimeoutMs = timeoutMs;
        _suffix = suffix;
        _log = log;
        _udp = new UdpClient(addr.AddressFamily);
        // 相手ポートが閉じているとき Windows は ICMP で受信を例外終了させるので無効化する
        const int SIO_UDP_CONNRESET = -1744830452;
        try { _udp.Client.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null); } catch { }
        _udp.Connect(Server);
        _rxThread = new Thread(RxLoop) { IsBackground = true, Name = "SynScanRx" };
        _rxThread.Start();
    }

    /// <summary>送信のみ（応答は受信スレッドが表示する）。</summary>
    public Task<string> SendAsync(string cmd)
    {
        var p = new Pending { Name = CommandName(cmd), SentTicks = Stopwatch.GetTimestamp() };
        lock (_lock) { _pending.Add(p); }
        var bytes = Encoding.ASCII.GetBytes(cmd + _suffix);
        _log.Write("TX", cmd);
        try
        {
            _udp.Send(bytes, bytes.Length);
        }
        catch (Exception ex)
        {
            lock (_lock) { _pending.Remove(p); }
            _log.Error($"送信失敗: {ex.Message}");
            p.Tcs.TrySetException(ex);
        }
        return p.Tcs.Task;
    }

    /// <summary>送信して応答を待つ。タイムアウト時は null。</summary>
    public string? Request(string cmd, int? timeoutMs = null)
    {
        var task = SendAsync(cmd);
        var to = timeoutMs ?? TimeoutMs;
        try
        {
            if (task.Wait(to)) return task.Result;
        }
        catch (AggregateException) { return null; }
        lock (_lock)
        {
            _pending.RemoveAll(x => x.Tcs.Task == task);
        }
        _log.Warn($"応答なし（{to} ms）: {cmd}");
        return null;
    }

    private void RxLoop()
    {
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (!_closing)
        {
            byte[] data;
            try { data = _udp.Receive(ref any); }
            catch (SocketException) { if (_closing) return; continue; }
            catch (ObjectDisposedException) { return; }

            var now = Stopwatch.GetTimestamp();
            var text = Encoding.ASCII.GetString(data).TrimEnd('\r', '\n', '\0');
            var fields = text.Split(',');
            Pending? match = null;
            lock (_lock)
            {
                if (fields.Length > 1)
                    match = _pending.FirstOrDefault(x =>
                        string.Equals(x.Name, fields[1], StringComparison.OrdinalIgnoreCase));
                match ??= _pending.FirstOrDefault();
                if (match != null) _pending.Remove(match);
            }
            double? rtt = match == null ? null : Stopwatch.GetElapsedTime(match.SentTicks, now).TotalMilliseconds;
            _log.Write("RX", text, rtt);
            match?.Tcs.TrySetResult(text);
        }
    }

    public static string CommandName(string cmd)
    {
        var i = cmd.IndexOf(',');
        return (i < 0 ? cmd : cmd[..i]).Trim();
    }

    /// <summary>"Ok,Name,v1,v2,..." の数値フィールドを取り出す。失敗時は null。</summary>
    public static double[]? ParseValues(string? resp)
    {
        if (resp == null) return null;
        var f = resp.Split(',');
        if (f.Length < 3 || !f[0].Equals("Ok", StringComparison.OrdinalIgnoreCase)) return null;
        var list = new List<double>();
        for (int i = 2; i < f.Length; i++)
        {
            if (!double.TryParse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
            list.Add(v);
        }
        return list.ToArray();
    }

    public void Dispose()
    {
        _closing = true;
        _udp.Dispose();
    }
}
