using System.Net;
using System.Net.Sockets;
using FourNect.Core.Network;

namespace FourNect.Services;

/// <summary>
/// Lightweight asynchronous UDP Distributed Display Protocol (DDP) receiver (default port 4048)
/// for syncing 4NECT strips with OpenRGB Effects, SignalRGB, or LedFx without blocking or queue growth.
/// </summary>
public sealed class DdpReceiverService : IDisposable
{
    private readonly object _lock = new();
    private readonly DdpPacketParser _parser = new();
    private UdpClient? _udpClient;
    private CancellationTokenSource? _cts;
    private Task? _receiveTask;
    private volatile DdpFrame _latestFrame = DdpFrame.Empty;
    private long _packetsTotal;
    private int _framesInCurrentSecond;
    private long _fpsWindowStartTickMs = Environment.TickCount64;
    private int _measuredFps;
    private int _activePort = DdpPacketParser.DefaultPort;
    private bool _disposed;

    public bool IsListening { get; private set; }
    public int ActivePort => _activePort;
    public long PacketsReceived => Interlocked.Read(ref _packetsTotal);
    public int IncomingFps => _measuredFps;
    public string LastSender { get; private set; } = string.Empty;
    public string StatusMessage { get; private set; } = "DDP-приёмник на паузе";

    public event Action<string>? StatusChanged;

    public bool Start(int port = DdpPacketParser.DefaultPort)
    {
        lock (_lock)
        {
            if (_disposed) return false;
            int targetPort = Math.Clamp(port <= 0 ? DdpPacketParser.DefaultPort : port, 1024, 65535);
            if (IsListening && _activePort == targetPort)
                return true;

            StopInternal();
            _parser.Reset();
            _activePort = targetPort;

            try
            {
                var client = new UdpClient();
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                client.Client.Bind(new IPEndPoint(IPAddress.Any, targetPort));
                client.Client.ReceiveBufferSize = 262144;

                _udpClient = client;
                _cts = new CancellationTokenSource();
                IsListening = true;
                _receiveTask = Task.Run(() => ReceiveLoopAsync(client, _cts.Token));
                SetStatus($"Слушаем UDP :{targetPort} (DDP / OpenRGB / SignalRGB)");
                return true;
            }
            catch (Exception ex)
            {
                IsListening = false;
                SetStatus($"Ошибка UDP :{targetPort} — {ex.Message}");
                return false;
            }
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            StopInternal();
            SetStatus("DDP-приёмник остановлен");
        }
    }

    public DdpFrame GetCurrentFrame()
    {
        var frame = _latestFrame;
        if (!frame.IsActive)
            return DdpFrame.Empty;

        long now = Environment.TickCount64;
        if (now - frame.ReceivedTickMs > 2500)
        {
            _measuredFps = 0;
            return DdpFrame.Empty;
        }
        return frame;
    }

    private async Task ReceiveLoopAsync(UdpClient client, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await client.ReceiveAsync(ct);
                Interlocked.Increment(ref _packetsTotal);
                long nowTick = Environment.TickCount64;

                if (_parser.TryProcessPacket(result.Buffer, out var frame, nowTick) && frame != null)
                {
                    // Single-slot atomic latest-frame publish: safely drops intermediate 120 FPS frames
                    _latestFrame = frame;
                    LastSender = result.RemoteEndPoint.Address.ToString();

                    _framesInCurrentSecond++;
                    long elapsed = nowTick - _fpsWindowStartTickMs;
                    if (elapsed >= 1000)
                    {
                        _measuredFps = (int)Math.Round(_framesInCurrentSecond * 1000.0 / elapsed);
                        _framesInCurrentSecond = 0;
                        _fpsWindowStartTickMs = nowTick;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                // Keep listening resiliently on malformed UDP datagrams
            }
        }
    }

    private void StopInternal()
    {
        IsListening = false;
        _measuredFps = 0;
        _latestFrame = DdpFrame.Empty;
        try { _cts?.Cancel(); } catch { }
        try { _udpClient?.Close(); } catch { }
        try { _udpClient?.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _udpClient = null;
        _cts = null;
    }

    private void SetStatus(string msg)
    {
        StatusMessage = msg;
        StatusChanged?.Invoke(msg);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            StopInternal();
        }
    }
}
