using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace NockleApp;

public enum Sky { Sun, Moon, PartSun, PartMoon, Cloud, Fog, Rain, Snow, Storm }
public record Place(string Name, double Lat, double Lon);
public record Forecast(double Now, double High, double Low, Sky Sky, string Words);

/// <summary>Open-Meteo: free, no account or key. It is sent only the city typed into the weather card.</summary>
public static class Weather
{
    static readonly HttpClient Http = MakeClient();
    static HttpClient MakeClient() { var h = new HttpClient { Timeout = TimeSpan.FromSeconds(12) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Nockle/1.0"); return h; }

    public static async Task<Place?> Find(string city)
    {
        string json = await Http.GetStringAsync($"https://geocoding-api.open-meteo.com/v1/search?count=1&language=en&format=json&name={Uri.EscapeDataString(city.Trim())}");
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var r) || r.GetArrayLength() == 0) return null;
        var p = r[0];
        return new(p.GetProperty("name").GetString()!, p.GetProperty("latitude").GetDouble(), p.GetProperty("longitude").GetDouble());
    }

    public static async Task<Forecast> Get(Place p) => Parse(await Http.GetStringAsync(string.Create(CultureInfo.InvariantCulture,
        $"https://api.open-meteo.com/v1/forecast?latitude={p.Lat}&longitude={p.Lon}&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1")));

    public static Forecast Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var now = doc.RootElement.GetProperty("current");
        var day = doc.RootElement.GetProperty("daily");
        bool light = now.GetProperty("is_day").GetInt32() == 1;
        // WMO weather codes
        var (sky, words) = now.GetProperty("weather_code").GetInt32() switch
        {
            0 => (light ? Sky.Sun : Sky.Moon, "Clear"),
            1 or 2 => (light ? Sky.PartSun : Sky.PartMoon, "Partly cloudy"),
            3 => (Sky.Cloud, "Cloudy"),
            45 or 48 => (Sky.Fog, "Fog"),
            >= 71 and <= 77 or 85 or 86 => (Sky.Snow, "Snow"),
            >= 95 => (Sky.Storm, "Storm"),
            >= 51 => (Sky.Rain, "Rain"),
            _ => (Sky.Cloud, "Cloudy"),
        };
        return new(now.GetProperty("temperature_2m").GetDouble(), day.GetProperty("temperature_2m_max")[0].GetDouble(), day.GetProperty("temperature_2m_min")[0].GetDouble(), sky, words);
    }
}

/// <summary>Pixel weather on the same 16 x 12 grid as the characters.</summary>
public sealed class SkyArt : FrameworkElement
{
    static readonly Brush Sun = B(0xFF, 0xC8, 0x4A), Ray = B(0xFF, 0xDF, 0x8C), RainDrop = B(0x62, 0xAE, 0xFF), Bolt = B(0xFF, 0xD8, 0x4D);
    readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(260) };
    int _f;
    Sky _sky;
    public Sky Sky { get => _sky; set { if (_sky == value) return; _sky = value; InvalidateVisual(); } }

    /// <summary>For the closed notch, which is always on screen: a picture that holds still.</summary>
    public bool Still { get; set; }

    public SkyArt()
    {
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        _t.Tick += (_, _) => { if (Critter.Rest) return; _f++; InvalidateVisual(); };
        IsVisibleChanged += (_, _) => _t.IsEnabled = IsVisible && !Still;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double u = Math.Min(ActualWidth / 16, ActualHeight / 12);
        if (u <= 0) return;
        Brush Moon = (Brush)FindResource("Moon"), Cloud = (Brush)FindResource("Cloud"), Shade = (Brush)FindResource("CloudLow");
        void R(Brush b, double x, double y, double w, double h) => dc.DrawRectangle(b, null, new Rect(x, y, w, h));
        void SunAt(double x, double y)
        {
            R(Sun, x + 1, y, 4, 6); R(Sun, x, y + 1, 6, 4);
            bool a = _f / 3 % 2 == 0;
            foreach (var (dx, dy) in a ? new[] { (2.5, -2.0), (2.5, 7), (-2, 2.5), (7, 2.5) } : [(-1.0, -1.0), (6, -1), (-1, 6), (6, 6)]) R(Ray, x + dx, y + dy, 1, 1);
        }
        void MoonAt(double x, double y)
        {
            R(Moon, x + 1, y, 3, 1); R(Moon, x, y + 1, 3, 4); R(Moon, x + 1, y + 5, 4, 1); R(Moon, x + 3, y + 4, 3, 1);
            if (_f / 4 % 3 != 0) R(Moon, x + 7, y + 1, 0.5, 0.5);
            if (_f / 4 % 3 != 1) R(Moon, x + 5, y - 1, 0.5, 0.5);
        }
        void CloudAt(double x, double y)
        {
            x += _f / 5 % 4 is 1 or 2 ? 0.5 : 0;
            R(Cloud, x + 3, y, 4, 2); R(Cloud, x + 1.5, y + 1, 8, 2); R(Cloud, x, y + 2.5, 11, 2); R(Shade, x + 0.5, y + 4.5, 10, 0.75);
        }
        dc.PushTransform(new ScaleTransform(u, u));
        switch (_sky)
        {
            case Sky.Sun: SunAt(5, 3); break;
            case Sky.Moon: MoonAt(5, 3); break;
            case Sky.PartSun: SunAt(8, 2.5); CloudAt(1, 5.5); break;
            case Sky.PartMoon: MoonAt(8, 1.5); CloudAt(1, 5.5); break;
            case Sky.Cloud: CloudAt(4, 1.5); CloudAt(1, 5.5); break;
            case Sky.Fog: for (int i = 0; i < 4; i++) R(i % 2 == 0 ? Cloud : Shade, 2 + (i + _f / 3) % 3, 2 + i * 2.25, 10, 1); break;
            default:
                CloudAt(2, 1);
                for (int i = 0; i < 4; i++)
                {
                    double fall = (_f * (_sky == Sky.Snow ? 0.5 : 1) + i * 1.5) % 4;
                    if (_sky == Sky.Snow) R(Moon, 3.5 + i * 2.5 + (int)fall % 2 * 0.5, 7.5 + fall, 1, 1);
                    else if (_sky == Sky.Rain || i is 0 or 3) R(RainDrop, 3.5 + i * 2.5, 7.25 + fall, 0.5, 1.25);
                }
                if (_sky == Sky.Storm && _f % 9 < 6) { R(Bolt, 7.5, 6.5, 1.5, 2); R(Bolt, 6.5, 8, 2, 1); R(Bolt, 6.5, 9, 1, 2); }
                break;
        }
        dc.Pop();
    }
    static Brush B(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
}
