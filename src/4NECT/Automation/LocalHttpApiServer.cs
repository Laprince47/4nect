using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FourNect.Core.Models;
using FourNect.Services;

namespace FourNect.Automation;

/// <summary>
/// Optional loopback-only (127.0.0.1) HTTP JSON API with constant-time Bearer token auth
/// for integrations such as Stream Deck, AutoHotkey, OBS, and CLI triggers.
/// Uses TcpListener on 127.0.0.1 so it never requires Windows UAC / netsh urlacl elevation.
/// </summary>
public sealed class LocalHttpApiServer : IDisposable
{
    private readonly StripNetworkManager _manager;
    private readonly object _lock = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private string _bearerToken = string.Empty;
    private int _port = 4789;
    private bool _disposed;

    public bool IsRunning { get; private set; }
    public string StatusMessage { get; private set; } = "Выключен";

    public event Action<string>? StatusChanged;

    public LocalHttpApiServer(StripNetworkManager manager)
    {
        _manager = manager;
    }

    public void ApplySettings(LocalApiSettings settings)
    {
        lock (_lock)
        {
            if (_disposed) return;
            StopInternal();

            _port = Math.Clamp(settings.Port <= 0 ? 4789 : settings.Port, 1024, 65535);
            _bearerToken = settings.BearerToken ?? string.Empty;

            if (!settings.Enabled)
            {
                SetStatus("Выключен (включите тумблером для Stream Deck / AHK / OBS)");
                return;
            }

            if (string.IsNullOrWhiteSpace(_bearerToken))
            {
                _bearerToken = ConfigStore.GenerateApiToken();
                settings.BearerToken = _bearerToken;
            }

            try
            {
                var listener = new TcpListener(IPAddress.Loopback, _port);
                listener.Start();
                _listener = listener;
                _cts = new CancellationTokenSource();
                IsRunning = true;
                _acceptTask = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
                SetStatus($"Активен на http://127.0.0.1:{_port}");
            }
            catch (Exception ex)
            {
                IsRunning = false;
                SetStatus($"Ошибка запуска на порту {_port}: {ex.Message}");
            }
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException)
            {
                client?.Dispose();
                break;
            }
            catch (ObjectDisposedException)
            {
                client?.Dispose();
                break;
            }
            catch
            {
                client?.Dispose();
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                client.SendTimeout = 3000;
                using var stream = client.GetStream();

                var request = await ReadHttpRequestAsync(stream, ct);
                if (request == null)
                    return;

                if (string.Equals(request.Method, "OPTIONS", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteJsonResponseAsync(stream, 204, "No Content", string.Empty);
                    return;
                }

                if (!ValidateBearerToken(request.AuthorizationHeader))
                {
                    await WriteJsonResponseAsync(stream, 401, "Unauthorized",
                        JsonSerializer.Serialize(new { ok = false, error = "Invalid or missing Bearer token" }));
                    return;
                }

                var (statusCode, statusText, json) = await DispatchAsync(request);
                await WriteJsonResponseAsync(stream, statusCode, statusText, json);
            }
            catch
            {
                // Ignore malformed client disconnect
            }
        }
    }

    private bool ValidateBearerToken(string? authHeader)
    {
        if (string.IsNullOrWhiteSpace(authHeader) || string.IsNullOrWhiteSpace(_bearerToken))
            return false;

        const string prefix = "Bearer ";
        if (!authHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        string supplied = authHeader[prefix.Length..].Trim();
        byte[] expectedBytes = Encoding.UTF8.GetBytes(_bearerToken);
        byte[] suppliedBytes = Encoding.UTF8.GetBytes(supplied);

        return expectedBytes.Length == suppliedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes);
    }

    private async Task<(int Code, string Status, string Json)> DispatchAsync(HttpRequestData req)
    {
        string path = req.Path.TrimEnd('/').ToLowerInvariant();
        if (string.IsNullOrEmpty(path)) path = "/";

        switch (path)
        {
            case "/status":
                return (200, "OK", BuildStatusJson());

            case "/power":
                {
                    string? rawOn = req.Query.GetValueOrDefault("on");
                    bool toggle = string.Equals(rawOn, "toggle", StringComparison.OrdinalIgnoreCase);
                    bool? desired = null;

                    if (string.Equals(rawOn, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(rawOn, "1", StringComparison.Ordinal) || string.Equals(rawOn, "on", StringComparison.OrdinalIgnoreCase))
                        desired = true;
                    else if (string.Equals(rawOn, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(rawOn, "0", StringComparison.Ordinal) || string.Equals(rawOn, "off", StringComparison.OrdinalIgnoreCase))
                        desired = false;

                    if (!string.IsNullOrWhiteSpace(req.Body))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(req.Body);
                            var root = doc.RootElement;
                            if (root.TryGetProperty("toggle", out var togEl) && togEl.ValueKind == JsonValueKind.True)
                                toggle = true;
                            if (root.TryGetProperty("on", out var onEl))
                            {
                                if (onEl.ValueKind == JsonValueKind.True) desired = true;
                                else if (onEl.ValueKind == JsonValueKind.False) desired = false;
                            }
                            else if (root.TryGetProperty("power", out var pwrEl))
                            {
                                if (pwrEl.ValueKind == JsonValueKind.True) desired = true;
                                else if (pwrEl.ValueKind == JsonValueKind.False) desired = false;
                            }
                        }
                        catch
                        {
                            return (400, "Bad Request", JsonSerializer.Serialize(new { ok = false, error = "Invalid JSON body" }));
                        }
                    }

                    bool targetPower = toggle ? !_manager.Config.MasterPower : (desired ?? !_manager.Config.MasterPower);
                    await _manager.SetMasterPowerAsync(targetPower);
                    return (200, "OK", BuildStatusJson());
                }

            case "/color":
                {
                    string? hex = req.Query.GetValueOrDefault("hex");
                    bool switchMode = !string.Equals(req.Query.GetValueOrDefault("switchMode"), "false", StringComparison.OrdinalIgnoreCase);

                    if (!string.IsNullOrWhiteSpace(req.Body))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(req.Body);
                            var root = doc.RootElement;
                            if (root.TryGetProperty("switchMode", out var swEl) && swEl.ValueKind == JsonValueKind.False)
                                switchMode = false;

                            if (root.TryGetProperty("hex", out var hexEl) && hexEl.ValueKind == JsonValueKind.String)
                            {
                                hex = hexEl.GetString();
                            }
                            else if (root.TryGetProperty("r", out var rEl) &&
                                     root.TryGetProperty("g", out var gEl) &&
                                     root.TryGetProperty("b", out var bEl))
                            {
                                byte r = (byte)Math.Clamp(rEl.GetInt32(), 0, 255);
                                byte g = (byte)Math.Clamp(gEl.GetInt32(), 0, 255);
                                byte b = (byte)Math.Clamp(bEl.GetInt32(), 0, 255);
                                hex = new RgbColor(r, g, b).ToHex();
                            }
                        }
                        catch
                        {
                            return (400, "Bad Request", JsonSerializer.Serialize(new { ok = false, error = "Invalid JSON body" }));
                        }
                    }

                    if (string.IsNullOrWhiteSpace(hex) || !_manager.SetStaticColorHex(hex, switchToStaticMode: switchMode))
                        return (400, "Bad Request", JsonSerializer.Serialize(new { ok = false, error = "Expected hex (#RRGGBB) or r/g/b" }));

                    return (200, "OK", BuildStatusJson());
                }

            case "/mode":
                {
                    string? modeText = req.Query.GetValueOrDefault("mode");
                    if (!string.IsNullOrWhiteSpace(req.Body))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(req.Body);
                            if (doc.RootElement.TryGetProperty("mode", out var modeEl) && modeEl.ValueKind == JsonValueKind.String)
                                modeText = modeEl.GetString();
                        }
                        catch
                        {
                            return (400, "Bad Request", JsonSerializer.Serialize(new { ok = false, error = "Invalid JSON body" }));
                        }
                    }

                    if (!TryParseControlMode(modeText, out var parsedMode))
                    {
                        return (400, "Bad Request", JsonSerializer.Serialize(new
                        {
                            ok = false,
                            error = "Unsupported mode. Use: StaticColor, IcEffect, Strobe, MusicSync, ScreenSync, ScreenMusicSync"
                        }));
                    }

                    _manager.SetControlMode(parsedMode, notifyExternal: true);
                    return (200, "OK", BuildStatusJson());
                }

            case "/brightness":
                {
                    int? valuePct = null;
                    int? deltaPct = null;

                    if (int.TryParse(req.Query.GetValueOrDefault("value"), out int qv)) valuePct = qv;
                    if (int.TryParse(req.Query.GetValueOrDefault("delta"), out int qd)) deltaPct = qd;

                    if (!string.IsNullOrWhiteSpace(req.Body))
                    {
                        try
                        {
                            using var doc = JsonDocument.Parse(req.Body);
                            var root = doc.RootElement;
                            if (root.TryGetProperty("value", out var vEl) && vEl.TryGetInt32(out int bv))
                                valuePct = bv;
                            else if (root.TryGetProperty("brightness", out var bEl) && bEl.TryGetInt32(out int bb))
                                valuePct = bb;
                            if (root.TryGetProperty("delta", out var dEl) && dEl.TryGetInt32(out int bd))
                                deltaPct = bd;
                        }
                        catch
                        {
                            return (400, "Bad Request", JsonSerializer.Serialize(new { ok = false, error = "Invalid JSON body" }));
                        }
                    }

                    if (valuePct.HasValue)
                        _manager.SetMasterBrightness(Math.Clamp(valuePct.Value, 1, 100) / 100.0, notifyExternal: true);
                    else if (deltaPct.HasValue)
                        _manager.AdjustMasterBrightness(Math.Clamp(deltaPct.Value, -100, 100) / 100.0);
                    else
                        return (400, "Bad Request", JsonSerializer.Serialize(new { ok = false, error = "Expected value (1..100) or delta" }));

                    return (200, "OK", BuildStatusJson());
                }

            default:
                return (404, "Not Found", JsonSerializer.Serialize(new
                {
                    ok = false,
                    error = "Unknown endpoint. Available: /status, /power, /color, /mode, /brightness"
                }));
        }
    }

    private string BuildStatusJson()
    {
        var cfg = _manager.Config;
        int connected = _manager.BleTransport.GetConnectedStripIds().Count;
        return JsonSerializer.Serialize(new
        {
            ok = true,
            power = cfg.MasterPower,
            mode = cfg.ControlMode.ToString(),
            brightness = (int)Math.Clamp(Math.Round(cfg.MasterBrightness * 100.0), 1, 100),
            color = cfg.StaticColorHex,
            fps = cfg.TargetFps,
            connectedStrips = connected,
            totalStrips = cfg.Strips.Count
        });
    }

    public static bool TryParseControlMode(string? input, out ControlMode mode)
    {
        mode = ControlMode.StaticColor;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        string clean = input.Trim().Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant();
        switch (clean)
        {
            case "static":
            case "staticcolor":
            case "color":
            case "цвет":
                mode = ControlMode.StaticColor;
                return true;
            case "effect":
            case "effects":
            case "iceffect":
            case "переливы":
                mode = ControlMode.IcEffect;
                return true;
            case "strobe":
            case "стробоскоп":
                mode = ControlMode.Strobe;
                return true;
            case "music":
            case "musicsync":
            case "audio":
            case "светомузыка":
                mode = ControlMode.MusicSync;
                return true;
            case "screen":
            case "screensync":
            case "ambilight":
            case "экран":
                mode = ControlMode.ScreenSync;
                return true;
            case "screenmusic":
            case "screenmusicsync":
            case "screen+music":
            case "screen+sound":
            case "экран+звук":
            case "экран+музыка":
                mode = ControlMode.ScreenMusicSync;
                return true;
            case "ddp":
            case "ddpnetwork":
            case "openrgb":
            case "signalrgb":
                mode = ControlMode.DdpNetwork;
                return true;
            default:
                return Enum.TryParse(input.Trim(), ignoreCase: true, out mode);
        }
    }

    private sealed record HttpRequestData(
        string Method,
        string Path,
        Dictionary<string, string> Query,
        string? AuthorizationHeader,
        string Body);

    private static async Task<HttpRequestData?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        byte[] buffer = new byte[8192];
        int totalRead = 0;
        int headerEnd = -1;

        while (totalRead < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct);
            if (n <= 0) break;
            totalRead += n;

            headerEnd = FindHeaderEnd(buffer.AsSpan(0, totalRead));
            if (headerEnd >= 0) break;
        }

        if (headerEnd < 0)
            return null;

        string headerText = Encoding.UTF8.GetString(buffer, 0, headerEnd);
        string[] lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;

        string[] requestLine = lines[0].Split(' ');
        if (requestLine.Length < 2) return null;

        string method = requestLine[0];
        string rawTarget = requestLine[1];
        string path = rawTarget;
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        int qIdx = rawTarget.IndexOf('?');
        if (qIdx >= 0)
        {
            path = rawTarget[..qIdx];
            string qs = rawTarget[(qIdx + 1)..];
            foreach (var pair in qs.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0)
                {
                    string k = Uri.UnescapeDataString(pair[..eq]);
                    string v = Uri.UnescapeDataString(pair[(eq + 1)..]);
                    query[k] = v;
                }
            }
        }

        string? authHeader = null;
        int contentLength = 0;
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            string name = lines[i][..colon].Trim();
            string val = lines[i][(colon + 1)..].Trim();
            if (string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase))
                authHeader = val;
            else if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
                int.TryParse(val, out contentLength);
        }

        int bodyStart = headerEnd + 4;
        int bodyAlready = Math.Max(0, totalRead - bodyStart);
        int targetBodyLen = Math.Clamp(contentLength, 0, 4096);
        string body = string.Empty;

        if (targetBodyLen > 0)
        {
            byte[] bodyBytes = new byte[targetBodyLen];
            int copied = Math.Min(bodyAlready, targetBodyLen);
            if (copied > 0)
                Array.Copy(buffer, bodyStart, bodyBytes, 0, copied);

            while (copied < targetBodyLen)
            {
                int n = await stream.ReadAsync(bodyBytes.AsMemory(copied, targetBodyLen - copied), ct);
                if (n <= 0) break;
                copied += n;
            }
            body = Encoding.UTF8.GetString(bodyBytes, 0, copied);
        }

        return new HttpRequestData(method, path, query, authHeader, body);
    }

    private static int FindHeaderEnd(ReadOnlySpan<byte> span)
    {
        for (int i = 0; i <= span.Length - 4; i++)
        {
            if (span[i] == '\r' && span[i + 1] == '\n' && span[i + 2] == '\r' && span[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static async Task WriteJsonResponseAsync(NetworkStream stream, int code, string status, string body)
    {
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        string header =
            $"HTTP/1.1 {code} {status}\r\n" +
            "Content-Type: application/json; charset=utf-8\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Access-Control-Allow-Origin: http://127.0.0.1\r\n" +
            "Access-Control-Allow-Headers: Authorization, Content-Type\r\n" +
            "Connection: close\r\n\r\n";

        byte[] headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes);
        if (bodyBytes.Length > 0)
            await stream.WriteAsync(bodyBytes);
        await stream.FlushAsync();
    }

    private void StopInternal()
    {
        IsRunning = false;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _listener = null;
    }

    private void SetStatus(string message)
    {
        StatusMessage = message;
        StatusChanged?.Invoke(message);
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
