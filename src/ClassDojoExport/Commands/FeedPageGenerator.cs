using System.Text;
using ClassDojoExport.ClassDojo;
using ClassDojoExport.ClassDojo.Models;
using Spectre.Console;

namespace ClassDojoExport.Commands;

/// <summary>
/// Builds a self-contained, offline-viewable HTML page ("index.html", at the export folder
/// root) that recreates the story feed: text, tags, photos/videos (referencing the
/// already-downloaded files in "photos/"), and sender avatars (downloaded here into
/// "metadata/media/" since they aren't part of the regular attachment download).
/// </summary>
public static class FeedPageGenerator
{
    private const string DefaultTitle = "ClassDojo Story Feed";

    public static async Task GenerateAsync(
        ClassDojoApiClient client,
        string exportFolder,
        List<PostMetadataRecord> posts,
        string? title,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate,
        CancellationToken ct)
    {
        var mediaDir = Path.Combine(exportFolder, "metadata", "media");
        Directory.CreateDirectory(mediaDir);

        Dictionary<string, string> avatarFiles = [];
        await AnsiConsole.Status().StartAsync("Building feed page...", async statusCtx =>
        {
            avatarFiles = await DownloadAvatarsAsync(client, mediaDir, posts, statusCtx, ct);
        });

        var resolvedTitle = string.IsNullOrWhiteSpace(title) ? DefaultTitle : title.Trim();
        var html = BuildHtml(posts, avatarFiles, resolvedTitle, startDate, endDate);
        await File.WriteAllTextAsync(Path.Combine(exportFolder, "index.html"), html, ct);
    }

    private static async Task<Dictionary<string, string>> DownloadAvatarsAsync(
        ClassDojoApiClient client,
        string mediaDir,
        List<PostMetadataRecord> posts,
        StatusContext statusCtx,
        CancellationToken ct)
    {
        var map = new Dictionary<string, string>();
        var uniqueUrls = posts
            .Select(p => p.HeaderAvatarUrl)
            .Concat(posts.SelectMany(p => p.Comments).Select(c => c.AvatarUrl))
            .Where(url => !string.IsNullOrEmpty(url))
            .Distinct()
            .ToList();

        var index = 0;
        foreach (var url in uniqueUrls)
        {
            index++;
            statusCtx.Status($"Building feed page... downloading avatars ({index}/{uniqueUrls.Count})");

            var fileName = $"avatar-{index:0000}{ResolveAvatarExtension(url!)}";
            try
            {
                await client.DownloadAttachmentAsync(url!, Path.Combine(mediaDir, fileName), ct);
                map[url!] = fileName;
            }
            catch
            {
                // An avatar is cosmetic; skip it rather than fail the whole export over one broken image.
            }
        }

        return map;
    }

    private static string ResolveAvatarExtension(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var ext = Path.GetExtension(uri.AbsolutePath);
            if (!string.IsNullOrEmpty(ext))
            {
                return ext;
            }
        }

        return ".jpg";
    }

    private static string BuildHtml(
        List<PostMetadataRecord> posts,
        Dictionary<string, string> avatarFiles,
        string title,
        DateTimeOffset? startDate,
        DateTimeOffset? endDate)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("<meta charset=\"utf-8\">");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.AppendLine($"<title>{Html(title)}</title>");
        sb.AppendLine("<style>").AppendLine(Css).AppendLine("</style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");

        sb.AppendLine("<div class=\"filter-row\">");
        sb.AppendLine("<label for=\"filter\">Show</label>");
        sb.AppendLine("<select id=\"filter\">");
        sb.AppendLine("<option value=\"all\" selected>All</option>");
        sb.AppendLine("<option value=\"student\">Student</option>");
        sb.AppendLine("<option value=\"school\">School</option>");
        sb.AppendLine("</select>");
        sb.AppendLine("<span id=\"filter-count\"></span>");
        sb.AppendLine("</div>");

        sb.AppendLine("<main>");
        sb.AppendLine($"<h1>{Html(title)}</h1>");
        sb.AppendLine($"<p class=\"range\">{Html(DescribeRange(posts, startDate, endDate))} &middot; {posts.Count} posts</p>");

        foreach (var post in posts.OrderByDescending(p => p.TimeUtc))
        {
            AppendPost(sb, post, avatarFiles);
        }

        sb.AppendLine("</main>");
        sb.AppendLine("<script>").AppendLine(FilterScript).AppendLine("</script>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    /// <summary>
    /// Always shows a concrete date range: --start/--end when given, otherwise the
    /// earliest/latest post actually in the feed.
    /// </summary>
    private static string DescribeRange(List<PostMetadataRecord> posts, DateTimeOffset? startDate, DateTimeOffset? endDate)
    {
        var effectiveStart = startDate ?? (posts.Count > 0 ? posts.Min(p => p.TimeUtc).ToLocalTime() : null);
        var effectiveEnd = endDate ?? (posts.Count > 0 ? posts.Max(p => p.TimeUtc).ToLocalTime() : null);

        if (effectiveStart is null || effectiveEnd is null)
        {
            return "No posts found";
        }

        return $"{effectiveStart:MMM d, yyyy} – {effectiveEnd:MMM d, yyyy}";
    }

    private static void AppendPost(StringBuilder sb, PostMetadataRecord post, Dictionary<string, string> avatarFiles)
    {
        sb.AppendLine($"<article class=\"post\" data-private=\"{(post.IsPrivate ? "true" : "false")}\">");
        sb.AppendLine("<header class=\"post-header\">");

        if (post.HeaderAvatarUrl is not null && avatarFiles.TryGetValue(post.HeaderAvatarUrl, out var avatarFile))
        {
            sb.AppendLine($"<img class=\"avatar\" src=\"metadata/media/{Html(Uri.EscapeDataString(avatarFile))}\" alt=\"\">");
        }
        else
        {
            sb.AppendLine("<div class=\"avatar avatar-placeholder\"></div>");
        }

        sb.AppendLine("<div class=\"post-header-text\">");
        sb.AppendLine($"<div class=\"sender\">{Html(post.SenderName ?? "Unknown sender")}</div>");
        sb.AppendLine(
            $"<div class=\"subtext\">{Html(post.ClassName ?? "")} &middot; {post.TimeUtc.ToLocalTime():MMM d, yyyy 'at' h:mm tt}</div>");
        sb.AppendLine("</div>");
        sb.AppendLine("</header>");

        if (post.Tags.Count > 0)
        {
            sb.AppendLine("<div class=\"tags\">");
            foreach (var tag in post.Tags)
            {
                sb.AppendLine($"<span class=\"tag\">{Html(tag)}</span>");
            }

            sb.AppendLine("</div>");
        }

        if (!string.IsNullOrWhiteSpace(post.Body))
        {
            sb.AppendLine($"<div class=\"body\">{Html(post.Body)}</div>");
        }

        if (post.Attachments.Count > 0)
        {
            sb.AppendLine("<div class=\"attachments\">");
            foreach (var attachment in post.Attachments)
            {
                var src = $"photos/{Uri.EscapeDataString(attachment.FileName)}";
                if (attachment.Type?.Contains("video", StringComparison.OrdinalIgnoreCase) == true)
                {
                    var poster = attachment.ThumbnailFileName is { Length: > 0 } thumb
                        ? $" poster=\"{Html($"photos/{Uri.EscapeDataString(thumb)}")}\""
                        : "";
                    sb.AppendLine($"<video controls preload=\"metadata\"{poster} src=\"{Html(src)}\"></video>");
                }
                else
                {
                    sb.AppendLine($"<a href=\"{Html(src)}\" target=\"_blank\"><img loading=\"lazy\" src=\"{Html(src)}\" alt=\"\"></a>");
                }
            }

            sb.AppendLine("</div>");
        }

        sb.AppendLine("<footer class=\"post-footer\">");
        sb.AppendLine($"<span>&#10084; {post.LikeCount}</span>");
        sb.AppendLine($"<span>&#128172; {post.CommentCount}</span>");
        sb.AppendLine("</footer>");

        if (post.Comments.Count > 0)
        {
            sb.AppendLine("<div class=\"comments\">");
            foreach (var comment in post.Comments)
            {
                sb.AppendLine("<div class=\"comment\">");

                if (comment.AvatarUrl is not null && avatarFiles.TryGetValue(comment.AvatarUrl, out var commentAvatarFile))
                {
                    sb.AppendLine($"<img class=\"avatar comment-avatar\" src=\"metadata/media/{Html(Uri.EscapeDataString(commentAvatarFile))}\" alt=\"\">");
                }
                else
                {
                    sb.AppendLine("<div class=\"avatar avatar-placeholder comment-avatar\"></div>");
                }

                sb.AppendLine("<div class=\"comment-body\">");
                sb.AppendLine($"<span class=\"comment-name\">{Html(comment.Name)}</span>");
                sb.AppendLine($"<span class=\"comment-time\">{comment.CommentedAt.ToLocalTime():MMM d, yyyy 'at' h:mm tt}</span>");
                sb.AppendLine($"<div class=\"comment-text\">{Html(comment.Body)}</div>");
                sb.AppendLine("</div>");

                sb.AppendLine("</div>");
            }

            sb.AppendLine("</div>");
        }

        sb.AppendLine("</article>");
    }

    private static string Html(string? text) => System.Net.WebUtility.HtmlEncode(text ?? "");

    private const string FilterScript = """
        (function () {
          var select = document.getElementById('filter');
          var posts = Array.prototype.slice.call(document.querySelectorAll('.post'));
          var countEl = document.getElementById('filter-count');

          function applyFilter() {
            var mode = select.value;
            var visible = 0;
            posts.forEach(function (post) {
              var isPrivate = post.getAttribute('data-private') === 'true';
              var show = mode === 'all' || (mode === 'student' && isPrivate) || (mode === 'school' && !isPrivate);
              post.style.display = show ? '' : 'none';
              if (show) visible++;
            });
            countEl.textContent = visible === posts.length ? '' : '(' + visible + ' of ' + posts.length + ' shown)';
          }

          select.addEventListener('change', applyFilter);
          applyFilter();
        })();
        """;

    private const string Css = """
        :root { color-scheme: light dark; }
        * { box-sizing: border-box; }
        body {
          font-family: -apple-system, Segoe UI, Roboto, Helvetica, Arial, sans-serif;
          margin: 0;
          background: #f2f2f2;
          color: #1a1a1a;
        }
        @media (prefers-color-scheme: dark) {
          body { background: #14171a; color: #f0f0f0; }
          .post { background: #1c2024; border-color: #33383d; }
          .subtext, .range, .post-footer { color: #a0a0a0; }
          .tag { background: #2a2f45; color: #cfd6ff; }
          .avatar-placeholder { background: #33383d; }
        }
        main { max-width: 700px; margin: 0 auto; padding: 1.5rem 1rem 4rem; }
        h1 { text-align: center; margin-bottom: 0.25rem; }
        .range { text-align: center; color: #666; margin-top: 0; margin-bottom: 1.5rem; }
        .filter-row {
          position: fixed;
          top: 0.6rem;
          right: 0.6rem;
          display: flex;
          align-items: center;
          gap: 0.3rem;
          font-size: 0.7rem;
          background: rgba(255, 255, 255, 0.92);
          border: 1px solid #ddd;
          border-radius: 999px;
          padding: 0.2rem 0.5rem;
          z-index: 10;
        }
        .filter-row label { color: #666; }
        .filter-row select {
          font: inherit;
          font-size: 0.7rem;
          padding: 0.05rem 0.2rem;
          border-radius: 4px;
          border: 1px solid #ccc;
          background: #fff;
          color: inherit;
        }
        #filter-count { color: #999; }
        @media (prefers-color-scheme: dark) {
          .filter-row { background: rgba(28, 32, 36, 0.92); border-color: #33383d; }
          .filter-row label { color: #a0a0a0; }
          .filter-row select { background: #1c2024; border-color: #33383d; }
          #filter-count { color: #777; }
        }
        .post {
          background: #fff;
          border: 1px solid #ddd;
          border-radius: 10px;
          padding: 1rem;
          margin-bottom: 1.25rem;
        }
        .post-header { display: flex; align-items: center; gap: 0.75rem; }
        .avatar, .avatar-placeholder {
          width: 44px; height: 44px; border-radius: 50%; object-fit: cover; flex-shrink: 0;
        }
        .avatar-placeholder { background: #ddd; }
        .sender { font-weight: 600; }
        .subtext { font-size: 0.85rem; color: #666; }
        .tags { margin-top: 0.5rem; }
        .tag {
          display: inline-block;
          background: #eef;
          border-radius: 999px;
          padding: 0.15rem 0.6rem;
          font-size: 0.8rem;
          margin-right: 0.35rem;
        }
        .body { margin-top: 0.75rem; white-space: pre-wrap; line-height: 1.4; }
        .attachments {
          display: grid;
          grid-template-columns: repeat(auto-fill, minmax(150px, 1fr));
          gap: 0.5rem;
          margin-top: 0.75rem;
        }
        .attachments img, .attachments video {
          width: 100%; height: 180px; object-fit: cover; border-radius: 8px; display: block; background: #000;
        }
        .post-footer { margin-top: 0.75rem; display: flex; gap: 1rem; color: #666; font-size: 0.9rem; }
        .comments { margin-top: 0.75rem; border-top: 1px solid #eee; padding-top: 0.75rem; }
        .comment { display: flex; gap: 0.6rem; margin-bottom: 0.6rem; }
        .comment:last-child { margin-bottom: 0; }
        .comment-avatar { width: 30px; height: 30px; }
        .comment-body { font-size: 0.9rem; }
        .comment-name { font-weight: 600; margin-right: 0.4rem; }
        .comment-time { color: #999; font-size: 0.75rem; }
        .comment-text { white-space: pre-wrap; margin-top: 0.1rem; }
        @media (prefers-color-scheme: dark) {
          .comments { border-top-color: #33383d; }
          .comment-time { color: #777; }
        }
        """;
}
