using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace InsiderHorizonDynamic.Engine;

public sealed record DetectedLocation(double Latitude, double Longitude, string Label, bool FromNetwork);

public static class LocationDetector
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static async Task<DetectedLocation> DetectAsync()
    {
        // Primary: ipwho.is (HTTPS, no key, clean JSON)
        try
        {
            using var resp = await Http.GetAsync("https://ipwho.is/");
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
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
        catch { }

        // Fallback: approximate longitude from local Windows timezone offset
        double offsetHours = TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.Now).TotalHours;
        double estLon = Math.Clamp(offsetHours * 15.0, -180.0, 180.0);
        return new DetectedLocation(40.0, estLon, $"Timezone Fallback ({TimeZoneInfo.Local.StandardName})", false);
    }
}
