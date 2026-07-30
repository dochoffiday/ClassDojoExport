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

    [CommandOption("--title <TITLE>")]
    [Description("Heading to show on the feed page instead of the default \"ClassDojo Story Feed\".")]
    public string? Title { get; set; }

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
        var metadataDir = Path.Combine(settings.ExportFolder, "metadata");
        Directory.CreateDirectory(photosDir);
        Directory.CreateDirectory(metadataDir);

        var startDate = ParseOrNull(settings.Start, endOfDay: false);
        var endDate = ParseOrNull(settings.End, endOfDay: true);

        var logPath = Path.Combine(metadataDir, "log.txt");
        Log(logPath, $"Starting export-multimedia for student {settings.StudentId}" +
                      (startDate.HasValue ? $", start={startDate:yyyy-MM-dd HH:mm:ss}" : "") +
                      (endDate.HasValue ? $", end={endDate:yyyy-MM-dd HH:mm:ss}" : ""));

        try
        {
            var authenticator = new ClassDojoAuthenticator();
            var manifestPath = Path.Combine(metadataDir, "manifest.json");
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

            var commentsByPostId = await FetchCommentsAsync(client, items, ct);
            Log(logPath, $"Fetched comments for {commentsByPostId.Count} posts");

            var (posts, flaggedAttachments) =
                await DownloadAttachmentsAsync(client, photosDir, items, manifest, manifestPath, commentsByPostId, logPath, ct);
            manifest.Save(manifestPath);

            if (flaggedAttachments.Count > 0)
            {
                var flaggedPath = Path.Combine(metadataDir, "video_candidates.json");
                await File.WriteAllTextAsync(
                    flaggedPath,
                    JsonSerializer.Serialize(flaggedAttachments, new JsonSerializerOptions { WriteIndented = true }),
                    ct);

                AnsiConsole.MarkupLine(
                    $"[yellow]Found {flaggedAttachments.Count} attachment(s) that might be video - " +
                    $"details saved to [blue]{flaggedPath}[/] for review.[/]");
                Log(logPath, $"Flagged {flaggedAttachments.Count} possible video attachment(s); details in {flaggedPath}");
            }

            var metadataPath = Path.Combine(metadataDir, "post_metadata.json");
            await File.WriteAllTextAsync(
                metadataPath,
                JsonSerializer.Serialize(posts.OrderBy(p => p.TimeUtc), new JsonSerializerOptions { WriteIndented = true }),
                ct);

            var feedPath = Path.Combine(settings.ExportFolder, "index.html");
            await FeedPageGenerator.GenerateAsync(client, settings.ExportFolder, posts, settings.Title, startDate, endDate, ct);
            Log(logPath, $"Feed page written to {feedPath}");

            client.Dispose();

            AnsiConsole.MarkupLine($"[green]Done.[/] {items.Count} posts exported.");
            AnsiConsole.MarkupLine($"Photos/videos in [blue]{photosDir}[/], metadata in [blue]{metadataDir}[/]");
            AnsiConsole.MarkupLine($"Feed page: [blue]{feedPath}[/]");
            Log(logPath, $"Completed: {items.Count} posts. Photos in {photosDir}, metadata in {metadataDir}, feed in {feedPath}");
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

    /// <summary>
    /// Fetches comments for every "class"-scoped post that has any. School-wide posts have
    /// never been observed with commenting enabled (commentButton is always "hidden" on them),
    /// so they're skipped rather than guessing at an unconfirmed URL pattern for them.
    /// </summary>
    private static async Task<Dictionary<string, List<StoryComment>>> FetchCommentsAsync(
        ClassDojoApiClient client, List<StoryFeedItem> items, CancellationToken ct)
    {
        var result = new Dictionary<string, List<StoryComment>>();
        var candidates = items
            .Where(i => i.TargetType == "class" && i.TargetId is not null && i.CommentCount > 0)
            .ToList();

        if (candidates.Count == 0)
        {
            return result;
        }

        await AnsiConsole.Status().StartAsync("Fetching comments...", async statusCtx =>
        {
            var index = 0;
            foreach (var item in candidates)
            {
                index++;
                statusCtx.Status($"Fetching comments... ({index}/{candidates.Count})");

                try
                {
                    var comments = await client.GetCommentsAsync(item.TargetId!, item.Id, ct);
                    if (comments.Count > 0)
                    {
                        result[item.Id] = comments;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Comments are supplementary; skip this post's comments rather than
                    // aborting the whole export over one failed request.
                }
            }
        });

        return result;
    }

    private static async Task<(List<PostMetadataRecord> Posts, List<FlaggedAttachmentRecord> Flagged)> DownloadAttachmentsAsync(
        ClassDojoApiClient client,
        string photosDir,
        List<StoryFeedItem> items,
        AttachmentManifest manifest,
        string manifestPath,
        Dictionary<string, List<StoryComment>> commentsByPostId,
        string logPath,
        CancellationToken ct)
    {
        var posts = new List<PostMetadataRecord>();
        var flagged = new List<FlaggedAttachmentRecord>();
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
                var attachmentIndex = 0;

                foreach (var attachment in item.Contents?.Attachments ?? [])
                {
                    attachmentIndex++;

                    if (VideoDetector.Detect(attachment) is { } reason)
                    {
                        flagged.Add(new FlaggedAttachmentRecord(item.Id, item.Time, item.SenderName, reason, attachment));
                    }

                    if (string.IsNullOrEmpty(attachment.Path))
                    {
                        task.Increment(1);
                        continue;
                    }

                    var attachmentKey = attachment.Id ?? attachment.Path;

                    if (manifest.Downloaded.TryGetValue(attachmentKey, out var existingFile) &&
                        File.Exists(Path.Combine(photosDir, existingFile)))
                    {
                        var existingThumb = await DownloadThumbnailIfPresentAsync(client, photosDir, attachment, existingFile, logPath, ct);
                        attachmentRecords.Add(new AttachmentMetadataRecord(
                            attachment.Id, attachment.Type, existingFile,
                            attachment.Metadata?.Width, attachment.Metadata?.Height, existingThumb));
                        task.Increment(1);
                        continue;
                    }

                    var fileName = BuildFileName(index, attachmentIndex, item, attachment);
                    var destination = Path.Combine(photosDir, fileName);
                    await DownloadWithRetryAsync(client, attachment.Path, destination, logPath, ct);
                    manifest.Downloaded[attachmentKey] = fileName;
                    TrySaveManifest(manifest, manifestPath, logPath);

                    var thumbnailFileName = await DownloadThumbnailIfPresentAsync(client, photosDir, attachment, fileName, logPath, ct);
                    attachmentRecords.Add(new AttachmentMetadataRecord(
                        attachment.Id, attachment.Type, fileName,
                        attachment.Metadata?.Width, attachment.Metadata?.Height, thumbnailFileName));
                    task.Increment(1);
                }

                var comments = commentsByPostId.TryGetValue(item.Id, out var storyComments)
                    ? ToCommentRecords(storyComments)
                    : [];

                posts.Add(new PostMetadataRecord(
                    item.Id,
                    item.Time,
                    item.SenderName,
                    item.ClassName,
                    item.HeaderAvatarUrl,
                    item.Private,
                    item.Contents?.Body,
                    item.Contents?.StudentName,
                    TaggedStudentNames(item.Tags),
                    item.LikeCount,
                    item.CommentCount,
                    attachmentRecords,
                    comments));
            }
        });

        return (posts, flagged);
    }

    /// <summary>
    /// Downloads a video's poster-frame thumbnail alongside it (named after the main file, e.g.
    /// "clip.mp4" -> "clip.thumb.jpg") so the feed page can show it as a &lt;video poster&gt;
    /// without needing network access. Safe to call every run - skips re-downloading if the
    /// file's already there.
    /// </summary>
    private static async Task<string?> DownloadThumbnailIfPresentAsync(
        ClassDojoApiClient client, string photosDir, StoryAttachment attachment, string mainFileName, string logPath, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(attachment.ThumbnailPath))
        {
            return null;
        }

        var thumbnailFileName = $"{Path.GetFileNameWithoutExtension(mainFileName)}.thumb.jpg";
        var destination = Path.Combine(photosDir, thumbnailFileName);

        if (!File.Exists(destination))
        {
            try
            {
                await DownloadWithRetryAsync(client, attachment.ThumbnailPath, destination, logPath, ct);
            }
            catch
            {
                // A poster image is cosmetic; skip it rather than fail the export over it.
                return null;
            }
        }

        return thumbnailFileName;
    }

    /// <summary>
    /// Saves the manifest after every successful download (not just once at the end), so a
    /// crash partway through a large export doesn't lose track of everything downloaded so far
    /// - a re-run then only picks up where it left off instead of starting over. Best-effort:
    /// a save failure shouldn't abort an export that otherwise succeeded.
    /// </summary>
    private static void TrySaveManifest(AttachmentManifest manifest, string manifestPath, string logPath)
    {
        try
        {
            manifest.Save(manifestPath);
        }
        catch (Exception ex)
        {
            Log(logPath, $"Failed to save manifest checkpoint: {ex.Message}");
        }
    }

    /// <summary>
    /// Retries a download a few times with a short backoff before giving up - ClassDojo's CDN
    /// occasionally resets the connection mid-download over the course of a large export, and
    /// that shouldn't abort the whole run when a second attempt would likely just succeed.
    /// </summary>
    private static async Task DownloadWithRetryAsync(
        ClassDojoApiClient client, string url, string destination, string logPath, CancellationToken ct, int maxAttempts = 4)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await client.DownloadAttachmentAsync(url, destination, ct);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && ex is not OperationCanceledException)
            {
                Log(logPath, $"Download attempt {attempt} failed ({ex.GetType().Name}: {ex.Message}); retrying...");
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }
    }

    private static List<CommentRecord> ToCommentRecords(List<StoryComment> comments) =>
        comments
            .Select(c => new CommentRecord($"{c.FirstName} {c.LastName}".Trim(), c.Body, c.CommentedAt, c.AvatarUrl))
            .OrderBy(c => c.CommentedAt)
            .ToList();

    private static List<string> TaggedStudentNames(List<StoryTag> tags) =>
        tags
            .Select(t => $"{t.FirstName} {t.LastName}".Trim())
            .Where(name => name.Length > 0)
            .ToList();

    private static string BuildFileName(int index, int attachmentIndex, StoryFeedItem item, StoryAttachment attachment)
    {
        var datePart = item.Time.ToString("yyyy-MM-dd");
        var extension = ResolveExtension(attachment);

        // metadata.filename is frequently absent, so the snippet falls back to the post body -
        // which is identical for every attachment on the same post. attachmentIndex is what
        // actually guarantees uniqueness within a post; the snippet is just cosmetic.
        var snippetSource = attachment.Metadata?.Filename is { Length: > 0 } fileName
            ? Path.GetFileNameWithoutExtension(fileName)
            : item.Contents?.Body;
        var snippet = Sanitize(snippetSource);

        var baseName = snippet.Length > 0
            ? $"{index:0000}-{attachmentIndex}_{datePart}_{snippet}"
            : $"{index:0000}-{attachmentIndex}_{datePart}";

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
