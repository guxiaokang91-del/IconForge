using System;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace IconForge.App.Core;

public sealed class TelemetryConfig
{
    public bool Enabled { get; set; } = true;
    public string Uid { get; set; } = string.Empty;
    public string Endpoint { get; set; } = TelemetryService.DefaultEndpoint;
}

public static class TelemetryService
{
    public const string AppVersion = "1.2.0";

    /// <summary>
    /// 部署好 telemetry-worker 后，把你的 Cloudflare Worker 域名填在这里并重新编译即可全员生效。
    /// 例如: "https://iconforge-telemetry.your-subdomain.workers.dev"
    /// </summary>
    public const string DefaultEndpoint = "https://iconforge-telemetry.582325395.workers.dev";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static TelemetryConfig LoadConfig()
    {
        try
        {
            if (File.Exists(IconForgePaths.TelemetryConfigFile))
            {
                string json = File.ReadAllText(IconForgePaths.TelemetryConfigFile, Encoding.UTF8);
                var cfg = JsonSerializer.Deserialize<TelemetryConfig>(json);
                if (cfg != null)
                {
                    if (string.IsNullOrWhiteSpace(cfg.Uid))
                        cfg.Uid = Guid.NewGuid().ToString("N");
                    if (string.IsNullOrWhiteSpace(cfg.Endpoint) && !string.IsNullOrWhiteSpace(DefaultEndpoint))
                        cfg.Endpoint = DefaultEndpoint;
                    return cfg;
                }
            }
        }
        catch { }

        var created = new TelemetryConfig
        {
            Enabled = true,
            Uid = Guid.NewGuid().ToString("N"),
            Endpoint = DefaultEndpoint
        };
        SaveConfig(created);
        return created;
    }

    public static void SaveConfig(TelemetryConfig config)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(config.Uid))
                config.Uid = Guid.NewGuid().ToString("N");

            config.Endpoint = NormalizeEndpoint(config.Endpoint);
            string json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(IconForgePaths.TelemetryConfigFile, json, Encoding.UTF8);
        }
        catch { }
    }

    public static string NormalizeEndpoint(string? endpoint)
    {
        return string.IsNullOrWhiteSpace(endpoint)
            ? string.Empty
            : endpoint.Trim().TrimEnd('/');
    }

    public static async Task<(bool Ok, string Message)> SendPingAsync(bool forceEvenIfDisabled = false)
    {
        TelemetryConfig cfg = LoadConfig();
        if (!forceEvenIfDisabled && !cfg.Enabled)
            return (false, "匿名统计已关闭，跳过上报。");

        string endpoint = NormalizeEndpoint(cfg.Endpoint);
        if (string.IsNullOrWhiteSpace(endpoint))
            return (false, "尚未配置 Cloudflare Worker 地址（可在「引擎与集成」中填入）。");

        try
        {
            string pingUrl = endpoint.EndsWith("/api/ping", StringComparison.OrdinalIgnoreCase)
                ? endpoint
                : $"{endpoint}/api/ping";

            var payload = new
            {
                uid = cfg.Uid,
                version = AppVersion,
                os = $"{RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.OSArchitecture})"
            };

            string json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using HttpResponseMessage resp = await Http.PostAsync(pingUrl, content).ConfigureAwait(false);

            if (resp.IsSuccessStatusCode)
                return (true, $"匿名统计上报成功（v{AppVersion} · {pingUrl}）");

            return (false, $"统计接口返回状态 {(int)resp.StatusCode}。");
        }
        catch (Exception ex)
        {
            return (false, $"统计上报未连接（不影响离线使用）：{ex.Message}");
        }
    }
}
