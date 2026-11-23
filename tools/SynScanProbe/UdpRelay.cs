using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SynScanProbe;

/// <summary>
/// UDP 中継モード（V-3、V-4 用）。
/// SatelliteTracker の接続先ポートをこの中継に向けると、SatelliteTracker と SynScan Pro の間の
/// 全データグラムを時刻付きで記録する。内容は変更しない。
/// MoveAxis は軸ごとに「rate≠0 を送ってから rate 0 を送るまで」の時間を集計する。
/// </summary>
public sealed class UdpRelay
{
    private readonly IPEndPoint _listen;
    private readonly IPEndPoint _server;
    private readonly ProbeLog _log;
    private readonly ConcurrentDictionary<IPEndPoint, UdpClient> _upstreams = new();
    private readonly MoveAxisTally _tally;

    public UdpRelay(IPEndPoint listen, IPEndPoint server, ProbeLog log)
    {
        _listen = listen;
        _server = server;
        _log = log;
        _tally = new MoveAxisTally(log);
    }

    public void Run(CancellationToken ct)
    {
        using var front = new UdpClient(_listen);
        DisableConnReset(front);
        _log.Info($"中継開始: {_listen} → {_server}（Ctrl+C で終了）");
        _log.Info($"SatelliteTracker の接続先を {_listen.Address} / ポート {_listen.Port} にしてください");
        ct.Register(() => front.Dispose());

        var any = new IPEndPoint(IPAddress.Any, 0);
        while (!ct.IsCancellationRequested)
        {
            byte[] data;
            try { data = front.Receive(ref any); }
            catch (SocketException) { continue; }
            catch (ObjectDisposedException) { break; }

            var client = new IPEndPoint(any.Address, any.Port);
            var up = _upstreams.GetOrAdd(client, c => CreateUpstream(c, front, ct));
            var text = Encoding.ASCII.GetString(data);
            _log.Write("C2S", Visible(text), peer: client.ToString());
            _tally.Analyze(text);
            try { up.Send(data, data.Length); }
            catch (Exception ex) { _log.Error($"転送失敗: {ex.Message}"); }
        }
        foreach (var u in _upstreams.Values) u.Dispose();
    }

    private UdpClient CreateUpstream(IPEndPoint client, UdpClient front, CancellationToken ct)
    {
        var up = new UdpClient(_server.AddressFamily);
        DisableConnReset(up);
        up.Connect(_server);
        var th = new Thread(() =>
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (!ct.IsCancellationRequested)
            {
                byte[] data;
                try { data = up.Receive(ref any); }
                catch (SocketException) { continue; }
                catch (ObjectDisposedException) { return; }
                _log.Write("S2C", Visible(Encoding.ASCII.GetString(data)), peer: client.ToString());
                try { front.Send(data, data.Length, client); }
                catch (ObjectDisposedException) { return; }
                catch (Exception ex) { _log.Error($"返送失敗: {ex.Message}"); }
            }
        }) { IsBackground = true, Name = $"Relay {client}" };
        th.Start();
        _log.Info($"新しいクライアント: {client}");
        return up;
    }

    private static string Visible(string s) =>
        s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\0", "\\0");

    private static void DisableConnReset(UdpClient u)
    {
        const int SIO_UDP_CONNRESET = -1744830452;
        try { u.Client.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null); } catch { }
    }
}
