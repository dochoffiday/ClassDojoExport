using System.Text.Json;

namespace ClassDojoExport.ClassDojo;

/// <summary>
/// Maps attachment IDs to the relative file they were saved as, so re-running an export
/// skips files already downloaded.
/// </summary>
public sealed class AttachmentManifest
{
    public Dictionary<string, string> Downloaded { get; set; } = new();

    public static AttachmentManifest? TryLoad(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<AttachmentManifest>(stream);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save(string path)
    {
        using var stream = File.Create(path);
        JsonSerializer.Serialize(stream, this, new JsonSerializerOptions { WriteIndented = true });
    }
}
