using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.Engine;

public sealed record SolarSnapshot(
    DateTimeOffset LocalTime,
    double ElevationDeg,
    double AzimuthDeg,
    double NoonElevationDeg,
    bool IsMorning,
    DateTimeOffset? Sunrise,
    DateTimeOffset? SolarNoon,
    DateTimeOffset? Sunset,
    SolarPhaseId PrimaryPhase,
    SolarPhaseId SecondaryPhase,
    float BlendFactor,
    bool RecommendedLightMode,
    double NormalizedDayCycle // 0..1 across 24h
);

/// <summary>
/// Offline NOAA solar position calculator and continuous 10-phase Horizon mapper.
/// </summary>
public static class SolarCalculator
{
    private const double Deg2Rad = Math.PI / 180.0;
    private const double Rad2Deg = 180.0 / Math.PI;

    public static (double ElevationDeg, double AzimuthDeg) ComputeSunPosition(DateTimeOffset localTime, double latitude, double longitude)
    {
        var utc = localTime.ToUniversalTime();
        double jd = ToJulianDay(utc);
        double jc = (jd - 2451545.0) / 36525.0;

        double geomMeanLongSun = (280.46646 + jc * (36000.76983 + jc * 0.0003032)) % 360.0;
        if (geomMeanLongSun < 0) geomMeanLongSun += 360.0;

        double geomMeanAnomSun = 357.52911 + jc * (35999.05029 - 0.0001537 * jc);
        double eccentEarthOrbit = 0.016708634 - jc * (0.000042037 + 0.0000001267 * jc);

        double anomRad = geomMeanAnomSun * Deg2Rad;
        double sunEqOfCtr = Math.Sin(anomRad) * (1.914602 - jc * (0.004817 + 0.000014 * jc))
                          + Math.Sin(2 * anomRad) * (0.019993 - 0.000101 * jc)
                          + Math.Sin(3 * anomRad) * 0.000289;

        double sunTrueLong = geomMeanLongSun + sunEqOfCtr;
        double sunAppLong = sunTrueLong - 0.00569 - 0.00478 * Math.Sin((125.04 - 1934.136 * jc) * Deg2Rad);

        double meanObliqEcliptic = 23.0 + (26.0 + ((21.448 - jc * (46.815 + jc * (0.00059 - jc * 0.001813))) / 60.0)) / 60.0;
        double obliqCorr = meanObliqEcliptic + 0.00256 * Math.Cos((125.04 - 1934.136 * jc) * Deg2Rad);

        double declRad = Math.Asin(Math.Sin(obliqCorr * Deg2Rad) * Math.Sin(sunAppLong * Deg2Rad));

        double varY = Math.Tan(obliqCorr * Deg2Rad / 2.0);
        varY *= varY;

        double l0Rad = geomMeanLongSun * Deg2Rad;
        double eqOfTimeMin = 4.0 * Rad2Deg * (
            varY * Math.Sin(2 * l0Rad)
            - 2 * eccentEarthOrbit * Math.Sin(anomRad)
            + 4 * eccentEarthOrbit * varY * Math.Sin(anomRad) * Math.Cos(2 * l0Rad)
            - 0.5 * varY * varY * Math.Sin(4 * l0Rad)
            - 1.25 * eccentEarthOrbit * eccentEarthOrbit * Math.Sin(2 * anomRad)
        );

        double utcMinutes = utc.Hour * 60.0 + utc.Minute + utc.Second / 60.0;
        double trueSolarTimeMin = (utcMinutes + eqOfTimeMin + 4.0 * longitude) % 1440.0;
        if (trueSolarTimeMin < 0) trueSolarTimeMin += 1440.0;

        double hourAngleDeg = trueSolarTimeMin / 4.0 < 0 ? trueSolarTimeMin / 4.0 + 180.0 : trueSolarTimeMin / 4.0 - 180.0;
        double hourAngleRad = hourAngleDeg * Deg2Rad;
        double latRad = latitude * Deg2Rad;

        double cosZenith = Math.Clamp(
            Math.Sin(latRad) * Math.Sin(declRad) + Math.Cos(latRad) * Math.Cos(declRad) * Math.Cos(hourAngleRad),
            -1.0, 1.0);
        double zenithDeg = Math.Acos(cosZenith) * Rad2Deg;
        double elevDeg = 90.0 - zenithDeg;

        // Atmospheric refraction correction
        double refrDeg = 0.0;
        if (elevDeg > 85.0) refrDeg = 0.0;
        else if (elevDeg > 5.0)
        {
            double t = Math.Tan(elevDeg * Deg2Rad);
            refrDeg = (58.1 / t - 0.07 / (t * t * t) + 0.000086 / Math.Pow(t, 5)) / 3600.0;
        }
        else if (elevDeg > -0.575)
        {
            refrDeg = (1735.0 + elevDeg * (-518.2 + elevDeg * (103.4 + elevDeg * (-12.79 + elevDeg * 0.711)))) / 3600.0;
        }
        else
        {
            refrDeg = (-20.772 / Math.Tan(elevDeg * Deg2Rad)) / 3600.0;
        }

        double correctedElev = elevDeg + refrDeg;

        double denom = Math.Cos(latRad) * Math.Sin(zenithDeg * Deg2Rad);
        double azDeg = 180.0;
        if (Math.Abs(denom) > 1e-6)
        {
            double cosAz = Math.Clamp((Math.Sin(latRad) * cosZenith - Math.Sin(declRad)) / denom, -1.0, 1.0);
            double ac = Math.Acos(cosAz) * Rad2Deg;
            azDeg = hourAngleDeg > 0 ? (ac + 180.0) % 360.0 : (540.0 - ac) % 360.0;
        }

        return (correctedElev, azDeg);
    }

    public static SolarSnapshot Evaluate(DateTimeOffset localTime, AppSettings settings)
    {
        if (settings.ScheduleMode == ScheduleMode.ManualPhase)
        {
            var (elev, az) = ComputeSunPosition(localTime, settings.Latitude, settings.Longitude);
            var (sr, sn, ss, noonElev) = FindDayEvents(localTime, settings.Latitude, settings.Longitude);
            var p = settings.ManualPhase;
            return new SolarSnapshot(
                localTime, elev, az, noonElev,
                localTime <= (sn ?? localTime.Date.AddHours(12)),
                sr, sn, ss,
                p, p, 0f,
                SolarPhaseCatalog.Get(p).IsLightMode,
                localTime.TimeOfDay.TotalHours / 24.0
            );
        }

        if (settings.ScheduleMode == ScheduleMode.FixedSchedule)
        {
            return EvaluateFixedSchedule(localTime, settings);
        }

        var (sunElev, sunAz) = ComputeSunPosition(localTime, settings.Latitude, settings.Longitude);
        var (sunrise, noon, sunset, maxElev) = FindDayEvents(localTime, settings.Latitude, settings.Longitude);

        bool isMorning = noon.HasValue ? localTime <= noon.Value : localTime.Hour < 12;

        // Adapt daytime threshold to seasonal noon height so winter midday still reaches full Daylight cleanly.
        double dayPeakThreshold = Math.Clamp(maxElev * 0.72, 10.0, 22.0);
        double morningMid = Math.Clamp(maxElev * 0.38, 5.0, 11.0);
        double goldenCenter = Math.Clamp(maxElev * 0.34, 4.5, 10.0);

        SolarPhaseId a, b;
        float blend;

        if (isMorning)
        {
            (a, b, blend) = MapPiecewise(sunElev, new[]
            {
                (-14.0, SolarPhaseId.DeepNight),
                (-9.0,  SolarPhaseId.PreDawn),
                (-3.5,  SolarPhaseId.Dawn),
                (1.5,   SolarPhaseId.Sunrise),
                (morningMid, SolarPhaseId.Morning),
                (dayPeakThreshold, SolarPhaseId.Daylight)
            });
        }
        else
        {
            (a, b, blend) = MapPiecewise(sunElev, new[]
            {
                (-14.0, SolarPhaseId.DeepNight),
                (-9.0,  SolarPhaseId.BlueHour),
                (-3.5,  SolarPhaseId.Twilight),
                (1.5,   SolarPhaseId.Sunset),
                (goldenCenter, SolarPhaseId.GoldenHour),
                (dayPeakThreshold, SolarPhaseId.Daylight)
            });
        }

        bool recLight = sunElev >= 0.5;
        return new SolarSnapshot(
            localTime, sunElev, sunAz, maxElev, isMorning,
            sunrise, noon, sunset,
            a, b, blend, recLight,
            localTime.TimeOfDay.TotalHours / 24.0
        );
    }

    private static SolarSnapshot EvaluateFixedSchedule(DateTimeOffset localTime, AppSettings settings)
    {
        double h = localTime.TimeOfDay.TotalHours;
        double srH = Math.Clamp(settings.FixedSunriseHour, 3.0, 11.0);
        double ssH = Math.Clamp(settings.FixedSunsetHour, srH + 4.0, 23.0);
        double noonH = (srH + ssH) * 0.5;

        var dayStart = new DateTimeOffset(localTime.Date, localTime.Offset);
        DateTimeOffset sr = dayStart.AddHours(srH);
        DateTimeOffset sn = dayStart.AddHours(noonH);
        DateTimeOffset ss = dayStart.AddHours(ssH);

        // Synthetic sun elevation curve aligned to fixed sunrise/sunset
        double synthElev;
        bool isMorning = h <= noonH;
        if (h >= srH && h <= ssH)
        {
            double u = (h - srH) / (ssH - srH); // 0..1
            synthElev = Math.Sin(u * Math.PI) * 45.0;
        }
        else
        {
            double nightLen = 24.0 - (ssH - srH);
            double dist = h > ssH ? (h - ssH) : (h + 24.0 - ssH);
            double u = dist / nightLen;
            synthElev = -Math.Sin(u * Math.PI) * 35.0;
        }

        SolarPhaseId a, b;
        float blend;
        if (isMorning)
        {
            (a, b, blend) = MapPiecewise(h, new[]
            {
                (srH - 1.5, SolarPhaseId.DeepNight),
                (srH - 0.9, SolarPhaseId.PreDawn),
                (srH - 0.4, SolarPhaseId.Dawn),
                (srH + 0.2, SolarPhaseId.Sunrise),
                (srH + 1.4, SolarPhaseId.Morning),
                (srH + 3.0, SolarPhaseId.Daylight)
            });
        }
        else
        {
            (a, b, blend) = MapPiecewise(h, new[]
            {
                (ssH - 2.6, SolarPhaseId.Daylight),
                (ssH - 1.1, SolarPhaseId.GoldenHour),
                (ssH - 0.1, SolarPhaseId.Sunset),
                (ssH + 0.5, SolarPhaseId.Twilight),
                (ssH + 1.1, SolarPhaseId.BlueHour),
                (ssH + 1.8, SolarPhaseId.DeepNight)
            });
        }

        return new SolarSnapshot(
            localTime, synthElev, isMorning ? 110 : 250, 45.0, isMorning,
            sr, sn, ss, a, b, blend, h >= srH && h < ssH, h / 24.0
        );
    }

    private static (SolarPhaseId A, SolarPhaseId B, float Blend) MapPiecewise(double value, (double Key, SolarPhaseId Phase)[] stops)
    {
        if (value <= stops[0].Key)
            return (stops[0].Phase, stops[0].Phase, 0f);
        if (value >= stops[^1].Key)
            return (stops[^1].Phase, stops[^1].Phase, 0f);

        for (int i = 0; i < stops.Length - 1; i++)
        {
            if (value >= stops[i].Key && value <= stops[i + 1].Key)
            {
                double span = stops[i + 1].Key - stops[i].Key;
                float t = span > 1e-6 ? (float)((value - stops[i].Key) / span) : 0f;
                // Hermite smoothstep for ultra-natural transitions
                t = t * t * (3f - 2f * t);
                return (stops[i].Phase, stops[i + 1].Phase, t);
            }
        }
        return (stops[0].Phase, stops[0].Phase, 0f);
    }

    private static readonly Lock DayEventsLock = new();
    private static (DateOnly Date, TimeSpan Offset, double Lat, double Lon) _cachedEventsKey;
    private static (DateTimeOffset? Sunrise, DateTimeOffset? SolarNoon, DateTimeOffset? Sunset, double MaxElev) _cachedEventsVal;
    private static bool _hasCachedEvents;

    public static (DateTimeOffset? Sunrise, DateTimeOffset? SolarNoon, DateTimeOffset? Sunset, double MaxElev)
        FindDayEvents(DateTimeOffset localTime, double lat, double lon)
    {
        var key = (DateOnly.FromDateTime(localTime.Date), localTime.Offset, Math.Round(lat, 4), Math.Round(lon, 4));
        lock (DayEventsLock)
        {
            if (_hasCachedEvents && _cachedEventsKey == key)
                return _cachedEventsVal;
        }

        var dayStart = new DateTimeOffset(localTime.Date, localTime.Offset);
        DateTimeOffset? sunrise = null;
        DateTimeOffset? sunset = null;
        DateTimeOffset? noon = null;
        double maxElev = -90.0;
        double prevElev = ComputeSunPosition(dayStart, lat, lon).ElevationDeg;

        // 5-minute coarse scan + linear refinement (< 15s accuracy), cached once per day per location.
        for (int m = 5; m <= 1440; m += 5)
        {
            var t = dayStart.AddMinutes(m);
            double e = ComputeSunPosition(t, lat, lon).ElevationDeg;
            if (e > maxElev)
            {
                maxElev = e;
                noon = t;
            }
            if (sunrise is null && prevElev < -0.5 && e >= -0.5)
            {
                double frac = (-0.5 - prevElev) / Math.Max(1e-6, e - prevElev);
                sunrise = dayStart.AddMinutes(m - 5 + frac * 5.0);
            }
            if (sunset is null && prevElev >= -0.5 && e < -0.5)
            {
                double frac = (prevElev - (-0.5)) / Math.Max(1e-6, prevElev - e);
                sunset = dayStart.AddMinutes(m - 5 + frac * 5.0);
            }
            prevElev = e;
        }

        var result = (sunrise, noon, sunset, maxElev);
        lock (DayEventsLock)
        {
            _cachedEventsKey = key;
            _cachedEventsVal = result;
            _hasCachedEvents = true;
        }
        return result;
    }

    private static double ToJulianDay(DateTimeOffset utc)
    {
        int y = utc.Year;
        int m = utc.Month;
        double d = utc.Day + (utc.Hour + (utc.Minute + utc.Second / 60.0) / 60.0) / 24.0;
        if (m <= 2) { y -= 1; m += 12; }
        int a = y / 100;
        int b = 2 - a + a / 4;
        return Math.Floor(365.25 * (y + 4716)) + Math.Floor(30.6001 * (m + 1)) + d + b - 1524.5;
    }
}
