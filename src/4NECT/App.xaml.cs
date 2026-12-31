using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using FourNect.Automation;
using FourNect.Core.Models;
using FourNect.Services;

namespace FourNect;

public sealed class CliCommandOptions
{
    public bool HasAnyCommand => Power != null || ColorHex != null || Mode != null || BrightnessPercent.HasValue;
    public bool StartMinimized { get; set; }
    public string? Power { get; set; }
    public string? ColorHex { get; set; }
    public ControlMode? Mode { get; set; }
    public int? BrightnessPercent { get; set; }
    public int? Port { get; set; }
    public string? Token { get; set; }

    public static CliCommandOptions Parse(string[] args)
    {
        var opts = new CliCommandOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i].Trim().ToLowerInvariant();
            string? next = i + 1 < args.Length ? args[i + 1] : null;

            switch (key)
            {
                case "--minimized":
                    opts.StartMinimized = true;
                    break;
                case "--power" when next != null:
                    opts.Power = next.Trim().ToLowerInvariant();
                    i++;
                    break;
                case "--color" when next != null:
                    opts.ColorHex = next.Trim();
                    i++;
                    break;
                case "--mode" when next != null:
                    if (LocalHttpApiServer.TryParseControlMode(next, out var m))
                        opts.Mode = m;
                    i++;
                    break;
                case "--brightness" when next != null:
                    if (int.TryParse(next.Trim(), out int brt))
                        opts.BrightnessPercent = Math.Clamp(brt, 1, 100);
                    i++;
                    break;
                case "--port" when next != null:
                    if (int.TryParse(next.Trim(), out int port))
                        opts.Port = Math.Clamp(port, 1024, 65535);
                    i++;
                    break;
                case "--token" when next != null:
                    opts.Token = next.Trim();
                    i++;
                    break;
            }
        }
        return opts;
    }
}

public partial class App : Application
{
    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var cli = CliCommandOptions.Parse(e.Args);
        if (cli.HasAnyCommand)
        {
            bool forwarded = await TryForwardCliToRunningApiAsync(cli);
            if (forwarded)
            {
                Shutdown(0);
                return;
            }
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var window = new MainWindow(cli.HasAnyCommand ? cli : null);
        MainWindow = window;
        if (!cli.StartMinimized)
        {
            window.Show();
        }
    }

    private static async Task<bool> TryForwardCliToRunningApiAsync(CliCommandOptions cli)
    {
        try
        {
            using var store = new ConfigStore();
            var cfg = store.Load();
            int port = cli.Port ?? cfg.Automation.LocalApi.Port;
            string token = !string.IsNullOrWhiteSpace(cli.Token) ? cli.Token : cfg.Automation.LocalApi.BearerToken;
            if (string.IsNullOrWhiteSpace(token))
                return false;

            using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1400) };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            string baseUrl = $"http://127.0.0.1:{port}";

            bool anySent = false;
            if (cli.Power != null)
            {
                object payload = cli.Power == "toggle"
                    ? new { toggle = true }
                    : new { on = cli.Power is "on" or "true" or "1" };
                using var resp = await http.PostAsync(
                    $"{baseUrl}/power",
                    new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));
                if (!resp.IsSuccessStatusCode) return false;
                anySent = true;
            }

            if (cli.ColorHex != null)
            {
                using var resp = await http.PostAsync(
                    $"{baseUrl}/color",
                    new StringContent(JsonSerializer.Serialize(new { hex = cli.ColorHex }), Encoding.UTF8, "application/json"));
                if (!resp.IsSuccessStatusCode) return false;
                anySent = true;
            }

            if (cli.Mode.HasValue)
            {
                using var resp = await http.PostAsync(
                    $"{baseUrl}/mode",
                    new StringContent(JsonSerializer.Serialize(new { mode = cli.Mode.Value.ToString() }), Encoding.UTF8, "application/json"));
                if (!resp.IsSuccessStatusCode) return false;
                anySent = true;
            }

            if (cli.BrightnessPercent.HasValue)
            {
                using var resp = await http.PostAsync(
                    $"{baseUrl}/brightness",
                    new StringContent(JsonSerializer.Serialize(new { value = cli.BrightnessPercent.Value }), Encoding.UTF8, "application/json"));
                if (!resp.IsSuccessStatusCode) return false;
                anySent = true;
            }

            return anySent;
        }
        catch
        {
            return false;
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError(e.Exception);
        MessageBox.Show(
            $"Произошла непредвиденная ошибка:\n{e.Exception.Message}\n\nПодробности записаны в %AppData%\\4NECT\\error.log",
            "4NECT — Ошибка",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            LogError(ex);
    }

    public static void LogError(Exception ex)
    {
        string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n";
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "4NECT");
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "error.log");
            File.AppendAllText(logPath, entry);
            return;
        }
        catch
        {
            // Fall back to application directory
        }

        try
        {
            string fallbackPath = Path.Combine(AppContext.BaseDirectory, "error.log");
            File.AppendAllText(fallbackPath, entry);
        }
        catch
        {
            // Ignore logging errors
        }
    }
}
