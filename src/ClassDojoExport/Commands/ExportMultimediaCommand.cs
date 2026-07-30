using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using ClassDojoExport.Auth;
using ClassDojoExport.ClassDojo;
using ClassDojoExport.ClassDojo.Models;
using Spectre.Console;
using Spectre.Console.Cli;

namespace ClassDojoExport.Commands;

public sealed class ExportMultimediaSettings : CommandSettings
{
    [CommandOption("--student-id <STUDENT_ID>")]
    [Description("The ClassDojo student ID whose story feed should be exported.")]
    public string StudentId { get; set; } = "";

    [CommandOption("--export-folder <FOLDER>")]
    [Description("Folder to write downloaded media and metadata into. Created if missing.")]
    public string ExportFolder { get; set; } = "";

    [CommandOption("--force-login")]
    [Description("Ignore any cached session and force an interactive login.")]
    public bool ForceLogin { get; set; }

    [CommandOption("--start <DATE>")]
    [Description("Only include posts on or after this date (e.g. 2026-01-01).")]
    public string? Start { get; set; }

    [CommandOption("--end <DATE>")]
    [Description("Only include posts on or before this date (e.g. 2026-05-20).")]
    public string? End { get; set; }

    public override ValidationResult Validate()
    {
        if (string.IsNullOrWhiteSpace(StudentId))
        {
            return ValidationResult.Error("--student-id is required.");
        }

        if (string.IsNullOrWhiteSpace(ExportFolder))
        {
            return ValidationResult.Error("--export-folder is required.");
        }

        if (Start is not null && !DateOption.TryParse(Start, endOfDay: false, out _))
        {
            return ValidationResult.Error($"Could not parse --start date '{Start}'. Try a format like 2026-01-01.");
        }

        if (End is not null && !DateOption.TryParse(End, endOfDay: true, out _))
        {
            return ValidationResult.Error($"Could not parse --end date '{End}'. Try a format like 2026-05-20.");
        }

        return ValidationResult.Success();
    }
}

/// <summary>
/// Parses --start/--end option values. A bare date (no time-of-day) is treated as the start
/// of that day for --start and the end of that day for --end, so "--end 2026-05-20" includes
/// everything posted on May 20th rather than stopping at midnight.
/// </summary>
internal static class DateOption
{
    public static bool TryParse(string text, bool endOfDay, out DateTimeOffset value)
    {
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            value = default;
            return false;
        }

        value = endOfDay && !text.Contains(':')
            ? new DateTimeOffset(parsed.Year, parsed.Month, parsed.Day, 23, 59, 59, 999, parsed.Offset)
            : parsed;
        return true;
    }
}

public sealed class ExportMultimediaCommand : AsyncCommand<ExportMultimediaSettings>
{
    protected override async Task<int> ExecuteAsync(CommandContext context, ExportMultimediaSettings settings, CancellationToken ct)
    {
        var photosDir = Path.Combine(settings.ExportFolder, "photos");
        var dataDir = Path.Combine(settings.ExportFolder, "data");
        Directory.CreateDirectory(photosDir);
        Directory.CreateDirectory(dataDir);

        var startDate = ParseOrNull(settings.Start, endOfDay: false);
        var endDate = ParseOrNull(settings.End, endOfDay: true);

        var logPath = Path.Combine(dataDir, "log.txt");
        Log(logPath, $"Starting export-multimedia for student {settings.StudentId}" +
                      (startDate.HasValue ? $", start={startDate:yyyy-MM-dd HH:mm:ss}" : "") +
                      (endDate.HasValue ? $", end={endDate:yyyy-MM-dd HH:mm:ss}" : ""));

        try
        {
            var authenticator = new ClassDojoAuthenticator();
            var manifestPath = Path.Combine(dataDir, "manifest.json");
            var manifest = AttachmentManifest.TryLoad(manifestPath) ?? new AttachmentManifest();

            var cookies = await authenticator.GetSessionCookiesAsync(settings.ForceLogin, ct);
            var client = new ClassDojoApiClient(cookies);

            List<StoryFeedItem> items;
            try
            {
                items = await CollectFeedAsync(client, settings.StudentId, startDate, endDate, ct);
            }
            catch (ClassDojoAuthException)
            {
                AnsiConsole.MarkupLine("[yellow]Cached session was rejected; re-authenticating...[/]");
                Log(logPath, "Cached session was rejected; re-authenticating");
                client.Dispose();
                cookies = await authenticator.GetSessionCookiesAsync(forceLogin: true, ct);
                client = new ClassDojoApiClient(cookies);
                items = await CollectFeedAsync(client, settings.StudentId, startDate, endDate, ct);
            }

            Log(logPath, $"Fetched {items.Count} posts from story feed");

            if (items.Count == 0)
            {
                var rangeNote = startDate.HasValue || endDate.HasValue ? " in the selected date range" : "";
                AnsiConsole.MarkupLine($"[yellow]No story feed items were found for this student{rangeNote}.[/]");
            }

            var posts = await DownloadAttachmentsAsync(client, photosDir, items, manifest, ct);
            manifest.Save(manifestPath);

            var metadataPath = Path.Combine(dataDir, "post_metadata.json");
            await File.WriteAllTextAsync(
                metadataPath,
                JsonSerializer.Serialize(posts.OrderBy(p => p.TimeUtc), new JsonSerializerOptions { WriteIndented = true }),
                ct);

            client.Dispose();

            AnsiConsole.MarkupLine($"[green]Done.[/] {items.Count} posts exported.");
            AnsiConsole.MarkupLine($"Photos/videos in [blue]{photosDir}[/], metadata in [blue]{dataDir}[/]");
            Log(logPath, $"Completed: {items.Count} posts. Photos in {photosDir}, data in {dataDir}");
            return 0;
        }
        catch (Exception ex)
        {
            Log(logPath, $"ERROR: {ex}");
            throw;
        }
    }

    private static void Log(string logPath, string message)
    {
        try
        {
            File.AppendAllText(logPath, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging is best-effort; never let a logging failure crash the export.
        }
    }

    private static DateTimeOffset? ParseOrNull(string? text, bool endOfDay) =>
        text is not null && DateOption.TryParse(text, endOfDay, out var value) ? value : null;

    private static async Task<List<StoryFeedItem>> CollectFeedAsync(
        ClassDojoApiClient client, string studentId, DateTimeOffset? startDate, DateTimeOffset? endDate, CancellationToken ct)
    {
        var items = new List<StoryFeedItem>();
        await AnsiConsole.Status().StartAsync("Fetching story feed...", async statusCtx =>
        {
            await foreach (var item in client.GetStoryFeedAsync(studentId, ct))
            {
                if (endDate.HasValue && item.Time > endDate.Value)
                {
                    // Still newer than the cutoff; keep scanning without collecting it.
                    continue;
                }

                if (startDate.HasValue && item.Time < startDate.Value)
                {
                    // The feed arrives newest-first, so once we're older than the start
                    // cutoff, everything remaining will be too - stop paging altogether.
                    break;
                }

                items.Add(item);
                statusCtx.Status($"Fetching story feed... {items.Count} posts found");
            }
        });
        return items;
    }

    private static async Task<List<PostMetadataRecord>> DownloadAttachmentsAsync(
        ClassDojoApiClient client,
        string photosDir,
        List<StoryFeedItem> items,
        AttachmentManifest manifest,
        CancellationToken ct)
    {
        var posts = new List<PostMetadataRecord>();
        var orderedItems = items.OrderBy(i => i.Time).ToList();
        var totalAttachments = Math.Max(orderedItems.Sum(i => i.Contents?.Attachments.Count ?? 0), 1);

        await AnsiConsole.Progress().StartAsync(async progressCtx =>
        {
            var task = progressCtx.AddTask("Downloading media", maxValue: totalAttachments);
            var index = 0;

            foreach (var item in orderedItems)
            {
                index++;
                var attachmentRecords = new List<AttachmentMetadataRecord>();

                foreach (var attachment in item.Contents?.Attachments ?? [])
                {
                    if (string.IsNullOrEmpty(attachment.Path))
                    {
                        task.Increment(1);
                        continue;
                    }

                    var attachmentKey = attachment.Id ?? attachment.Path;

                    if (manifest.Downloaded.TryGetValue(attachmentKey, out var existingFile) &&
                        File.Exists(Path.Combine(photosDir, existingFile)))
                    {
                        attachmentRecords.Add(new AttachmentMetadataRecord(
                            attachment.Id, attachment.Type, existingFile,
                            attachment.Metadata?.Width, attachment.Metadata?.Height));
                        task.Increment(1);
                        continue;
                    }

                    var fileName = BuildFileName(index, item, attachment);
                    var destination = Path.Combine(photosDir, fileName);
                    await client.DownloadAttachmentAsync(attachment.Path, destination, ct);
                    manifest.Downloaded[attachmentKey] = fileName;

                    attachmentRecords.Add(new AttachmentMetadataRecord(
                        attachment.Id, attachment.Type, fileName,
                        attachment.Metadata?.Width, attachment.Metadata?.Height));
                    task.Increment(1);
                }

                posts.Add(new PostMetadataRecord(
                    item.Id,
                    item.Time,
                    item.SenderName,
                    item.ClassName,
                    item.Contents?.Body,
                    item.Contents?.StudentName,
                    TaggedStudentNames(item.Tags),
                    item.LikeCount,
                    item.CommentCount,
                    attachmentRecords));
            }
        });

        return posts;
    }

    private static List<string> TaggedStudentNames(List<StoryTag> tags) =>
        tags
            .Select(t => $"{t.FirstName} {t.LastName}".Trim())
            .Where(name => name.Length > 0)
            .ToList();

    private static string BuildFileName(int index, StoryFeedItem item, StoryAttachment attachment)
    {
        var datePart = item.Time.ToString("yyyy-MM-dd");
        var extension = ResolveExtension(attachment);

        var snippetSource = attachment.Metadata?.Filename is { Length: > 0 } fileName
            ? Path.GetFileNameWithoutExtension(fileName)
            : item.Contents?.Body;
        var snippet = Sanitize(snippetSource);

        var baseName = snippet.Length > 0
            ? $"{index:0000}_{datePart}_{snippet}"
            : $"{index:0000}_{datePart}";

        return $"{baseName}{extension}";
    }

    private static string ResolveExtension(StoryAttachment attachment)
    {
        // The download URL's extension reflects what's actually served (ClassDojo sometimes
        // transcodes, e.g. serving .webp bytes at a URL for an originally-uploaded .png), while
        // metadata.filename is just the original upload name and can disagree with that. Trust
        // the URL first so the saved file's extension always matches its real contents.
        if (!string.IsNullOrEmpty(attachment.Path) &&
            Uri.TryCreate(attachment.Path, UriKind.Absolute, out var uri))
        {
            var ext = Path.GetExtension(uri.AbsolutePath);
            if (!string.IsNullOrEmpty(ext))
            {
                return ext;
            }
        }

        if (attachment.Metadata?.Filename is { Length: > 0 } fileName)
        {
            var ext = Path.GetExtension(fileName);
            if (!string.IsNullOrEmpty(ext))
            {
                return ext;
            }
        }

        return attachment.Type?.Contains("video", StringComparison.OrdinalIgnoreCase) == true
            ? ".mp4"
            : ".jpg";
    }

    private static string Sanitize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(text.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        cleaned = string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return cleaned.Length > 50 ? cleaned[..50].TrimEnd() : cleaned;
    }
}
