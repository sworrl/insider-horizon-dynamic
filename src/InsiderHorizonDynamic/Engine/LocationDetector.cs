using System.Net.Http;
using System.Text.Json;

namespace InsiderHorizonDynamic.Engine;

public sealed record DetectedLocation(double Latitude, double Longitude, string Label, bool FromNetwork);

public static class LocationDetector
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        };
        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("InsiderHorizonDynamic/1.3.0");
        return client;
    }

    public static async Task<DetectedLocation> DetectAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var resp = await Http.GetAsync(new Uri("https://ipwho.is/"), cancellationToken);
            if (resp.IsSuccessStatusCode)
            {
                string body = await resp.Content.ReadAsStringAsync(cancellationToken);
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("success", out var ok) && ok.GetBoolean() &&
                    root.TryGetProperty("latitude", out var latEl) &&
                    root.TryGetProperty("longitude", out var lonEl))
                {
                    string city = root.TryGetProperty("city", out var c) ? c.GetString() ?? "" : "";
                    string region = root.TryGetProperty("region_code", out var r) ? r.GetString() ?? "" : "";
                    string label = string.IsNullOrWhiteSpace(city) ? "Detected Location" :
                                   string.IsNullOrWhiteSpace(region) ? city : $"{city}, {region}";
                    return new DetectedLocation(latEl.GetDouble(), lonEl.GetDouble(), label, true);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            AppLog.Warn("IP geolocation lookup failed; using timezone fallback.", ex);
        }

        double offsetHours = TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.Now).TotalHours;
        double estLon = Math.Clamp(offsetHours * 15.0, -180.0, 180.0);
        return new DetectedLocation(40.0, estLon, $"Timezone Fallback ({TimeZoneInfo.Local.StandardName})", false);
    }
}
