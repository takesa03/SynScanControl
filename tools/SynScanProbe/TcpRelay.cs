using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SynScanProbe;

/// <summary>
/// TCP 中継モード（V-3、V-4 用）。SatelliteTracker は SynScan Pro の TCP 11882 番に接続するため、
/// 別のポート（既定 11883）で受けて SynScan Pro の TCP ポートへそのまま転送し、両方向を時刻付きで記録する。
/// 内容は変更しない（rate の上限チェックもしない）。
/// TCP の区切りは未確認なので、受信したかたまりごとに記録し、\r \n \0 ; で区切った各部分を MoveAxis として集計する。
/// </summary>
public sealed class TcpRelay
{
    private readonly IPEndPoint _listen;
    private readonly IPEndPoint _server;
    private readonly ProbeLog _log;
    private readonly MoveAxisTally _tally;

    public TcpRelay(IPEndPoint listen, IPEndPoint server, ProbeLog log)
    {
        _listen = listen;
        _server = server;
        _log = log;
        _tally = new MoveAxisTally(log);
    }

    public void Run(CancellationToken ct)
    {
        var listener = new TcpListener(_listen);
        listener.Start();
        _log.Info($"TCP 中継開始: {_listen} → {_server}（Ctrl+C で終了）");
        _log.Info($"SatelliteTracker の接続先を {_listen.Address} / ポート {_listen.Port} にしてください");
        ct.Register(() => listener.Stop());

        while (!ct.IsCancellationRequested)
        {
            TcpClient front;
            try { front = listener.AcceptTcpClient(); }
            catch (SocketException) { if (ct.IsCancellationRequested) break; continue; }
            catch (ObjectDisposedException) { break; }

            var peer = front.Client.RemoteEndPoint?.ToString() ?? "?";
            var up = new TcpClient(_server.AddressFamily);
            try { up.Connect(_server); }
            catch (Exception ex)
            {
                _log.Error($"SynScan Pro {_server} に接続できません: {ex.Message}");
                front.Dispose();
                up.Dispose();
                continue;
            }
            front.NoDelay = true;
            up.NoDelay = true;
            _log.Info($"新しいクライアント: {peer}");

            var pair = new[] { front, up };
            StartPump(front, up, "C2S", peer, analyze: true, pair);
            StartPump(up, front, "S2C", peer, analyze: false, pair);
        }
    }

    private void StartPump(TcpClient from, TcpClient to, string kind, string peer, bool analyze, TcpClient[] pair)
    {
        var th = new Thread(() =>
        {
            var buf = new byte[4096];
            try
            {
                var src = from.GetStream();
                var dst = to.GetStream();
                while (true)
                {
                    int n = src.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    _log.Write(kind, MoveAxisTally.Visible(buf, n), peer: peer);
                    if (analyze)
                    {
                        var text = Encoding.ASCII.GetString(buf, 0, n);
                        foreach (var part in text.Split('\r', '\n', '\0', ';'))
                            if (part.Length > 0) _tally.Analyze(part);
                    }
                    dst.Write(buf, 0, n);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException)
            {
                // 片側が閉じた
            }
            _log.Info($"{kind} 終了: {peer}");
            foreach (var c in pair) c.Dispose();
        }) { IsBackground = true, Name = $"TcpRelay {kind} {peer}" };
        th.Start();
    }
}
