using System.Text.Json;
using ClassDojoExport.ClassDojo.Models;

namespace ClassDojoExport.Commands;

/// <summary>
/// No confirmed real-world sample of a ClassDojo video attachment exists yet, so this casts a
/// wide net rather than trusting a single assumed field (attachment.Type == "video") -
/// checking contentType, the file extension, and any unmapped JSON field that mentions "video"
/// (captured via StoryAttachment's [JsonExtensionData]) catches it even if that assumption
/// turns out wrong.
/// </summary>
internal static class VideoDetector
{
    private static readonly string[] VideoExtensions = [".mp4", ".mov", ".m4v", ".webm", ".avi", ".mkv", ".3gp"];

    /// <summary>Returns a human-readable reason it was flagged, or null if it looks like an ordinary photo.</summary>
    public static string? Detect(StoryAttachment attachment)
    {
        if (attachment.Type?.Contains("video", StringComparison.OrdinalIgnoreCase) == true)
        {
            return $"attachment.type = \"{attachment.Type}\"";
        }

        if (attachment.ContentType?.Contains("video", StringComparison.OrdinalIgnoreCase) == true)
        {
            return $"attachment.contentType = \"{attachment.ContentType}\"";
        }

        if (HasVideoExtension(attachment.Path))
        {
            return $"download URL has a video file extension ({Path.GetExtension(new Uri(attachment.Path!).AbsolutePath)})";
        }

        if (attachment.Metadata?.Filename is { Length: > 0 } filename && HasVideoExtension(filename))
        {
            return $"metadata.filename has a video file extension ({Path.GetExtension(filename)})";
        }

        if (attachment.Extra is not null)
        {
            foreach (var (key, value) in attachment.Extra)
            {
                if (key.Contains("video", StringComparison.OrdinalIgnoreCase))
                {
                    return $"unrecognized JSON field named \"{key}\"";
                }

                if (value.ValueKind == JsonValueKind.String &&
                    value.GetString()?.Contains("video", StringComparison.OrdinalIgnoreCase) == true)
                {
                    return $"unrecognized JSON field \"{key}\" mentions \"video\"";
                }
            }
        }

        return null;
    }

    private static bool HasVideoExtension(string? pathOrUrl)
    {
        if (string.IsNullOrEmpty(pathOrUrl))
        {
            return false;
        }

        var path = Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var uri) ? uri.AbsolutePath : pathOrUrl;
        var ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && VideoExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
    }
}
