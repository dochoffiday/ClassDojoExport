using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClassDojoExport.Auth;

public sealed class SessionCache
{
    [JsonPropertyName("savedAtUtc")]
    public DateTimeOffset SavedAtUtc { get; set; }

    [JsonPropertyName("cookies")]
    public List<CachedCookie> Cookies { get; set; } = [];

    public bool HasExpiredCookie(DateTimeOffset now)
    {
        var nowUnix = now.ToUnixTimeSeconds();
        return Cookies.Any(c => c.Expires >= 0 && c.Expires < nowUnix);
    }

    private static string CacheFilePath()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ClassDojoExport");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "session.json");
    }

    public static SessionCache? TryLoad()
    {
        var path = CacheFilePath();
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<SessionCache>(stream);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save()
    {
        var path = CacheFilePath();
        using var stream = File.Create(path);
        JsonSerializer.Serialize(stream, this, new JsonSerializerOptions { WriteIndented = true });
    }
}
