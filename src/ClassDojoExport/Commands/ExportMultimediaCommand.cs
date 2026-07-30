using System.ComponentModel;
using System.Text.Json;
using ClassDojoExport.Auth;
using ClassDojoExport.ClassDojo;
using ClassDojoExport.ClassDojo.Models;
using Spectre.Console;
using Spectre.Console.Cli;

namespace ClassDojoExport.Commands;

public sealed class ExportMultimediaSettings : CommandSettings
{
    [CommandArgument(0, "<student-id>")]
    [Description("The ClassDojo student ID whose story feed should be exported.")]
    public string StudentId { get; set; } = "";

    [CommandArgument(1, "<export-folder>")]
    [Description("Folder to write downloaded media and metadata into. Created if missing.")]
    public string ExportFolder { get; set; } = "";

    [CommandOption("--force-login")]
    [Description("Ignore any cached session and force an interactive login.")]
    public bool ForceLogin { get; set; }
}

public sealed class ExportMultimediaCommand : AsyncCommand<ExportMultimediaSettings>
{
    protected override async Task<int> ExecuteAsync(CommandContext context, ExportMultimediaSettings settings, CancellationToken ct)
    {
        Directory.CreateDirectory(settings.ExportFolder);

        var authenticator = new ClassDojoAuthenticator();
        var manifestPath = Path.Combine(settings.ExportFolder, "manifest.json");
        var manifest = AttachmentManifest.TryLoad(manifestPath) ?? new AttachmentManifest();

        var cookies = await authenticator.GetSessionCookiesAsync(settings.ForceLogin, ct);
        var client = new ClassDojoApiClient(cookies);

        List<StoryFeedItem> items;
        try
        {
            items = await CollectFeedAsync(client, settings.StudentId, ct);
        }
        catch (ClassDojoAuthException)
        {
            AnsiConsole.MarkupLine("[yellow]Cached session was rejected; re-authenticating...[/]");
            client.Dispose();
            cookies = await authenticator.GetSessionCookiesAsync(forceLogin: true, ct);
            client = new ClassDojoApiClient(cookies);
            items = await CollectFeedAsync(client, settings.StudentId, ct);
        }

        if (items.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No story feed items were found for this student.[/]");
        }

        var posts = await DownloadAttachmentsAsync(client, settings.ExportFolder, items, manifest, ct);
        manifest.Save(manifestPath);

        var metadataPath = Path.Combine(settings.ExportFolder, "post_metadata.json");
        await File.WriteAllTextAsync(
            metadataPath,
            JsonSerializer.Serialize(posts.OrderBy(p => p.TimeUtc), new JsonSerializerOptions { WriteIndented = true }),
            ct);

        client.Dispose();

        AnsiConsole.MarkupLine($"[green]Done.[/] {items.Count} posts exported to [blue]{settings.ExportFolder}[/].");
        AnsiConsole.MarkupLine($"Metadata written to [blue]{metadataPath}[/]");
        return 0;
    }

    private static async Task<List<StoryFeedItem>> CollectFeedAsync(
        ClassDojoApiClient client, string studentId, CancellationToken ct)
    {
        var items = new List<StoryFeedItem>();
        await AnsiConsole.Status().StartAsync("Fetching story feed...", async statusCtx =>
        {
            await foreach (var item in client.GetStoryFeedAsync(studentId, ct))
            {
                items.Add(item);
                statusCtx.Status($"Fetching story feed... {items.Count} posts found");
            }
        });
        return items;
    }

    private static async Task<List<PostMetadataRecord>> DownloadAttachmentsAsync(
        ClassDojoApiClient client,
        string exportFolder,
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
                        File.Exists(Path.Combine(exportFolder, existingFile)))
                    {
                        attachmentRecords.Add(new AttachmentMetadataRecord(
                            attachment.Id, attachment.Type, existingFile,
                            attachment.Metadata?.Width, attachment.Metadata?.Height));
                        task.Increment(1);
                        continue;
                    }

                    var fileName = BuildFileName(index, item, attachment);
                    var destination = Path.Combine(exportFolder, fileName);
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
