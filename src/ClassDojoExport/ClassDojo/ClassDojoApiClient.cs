using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ClassDojoExport.Auth;
using ClassDojoExport.ClassDojo.Models;

namespace ClassDojoExport.ClassDojo;

public sealed class ClassDojoApiClient : IDisposable
{
    public const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

    private readonly HttpClient _http;

    public ClassDojoApiClient(IEnumerable<CachedCookie> cookies)
    {
        var container = new CookieContainer();
        foreach (var c in cookies)
        {
            var domain = c.Domain.TrimStart('.');
            try
            {
                container.Add(new Cookie(c.Name, c.Value, c.Path, domain));
            }
            catch (CookieException)
            {
                // Skip cookies the BCL considers malformed (e.g. odd path/domain combos).
            }
        }

        var handler = new HttpClientHandler
        {
            CookieContainer = container,
        };
        _http = new HttpClient(handler);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>
    /// Fetches every page of a student's story feed, following "_links.next.href" until exhausted.
    /// </summary>
    /// <remarks>
    /// ClassDojo's "_links.next.href" doesn't reliably disappear at the end of the feed (in
    /// observed responses it can equal "_links.prev.href" verbatim), so pagination also stops
    /// once a page comes back empty or the next link stops making progress, plus a generous
    /// hard cap as a last-resort guard against an infinite loop.
    /// </remarks>
    public async IAsyncEnumerable<StoryFeedItem> GetStoryFeedAsync(
        string studentId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        const int maxPages = 500;

        var url = $"https://home.classdojo.com/api/storyFeed?withStudentCommentsAndLikes=true&withSyntheticPosts=true&studentId={Uri.EscapeDataString(studentId)}";

        for (var page = 0; !string.IsNullOrEmpty(url) && page < maxPages; page++)
        {
            using var response = await _http.GetAsync(url, ct);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new ClassDojoAuthException(
                    $"ClassDojo rejected the request with {(int)response.StatusCode} {response.StatusCode}. The session has likely expired.");
            }

            response.EnsureSuccessStatusCode();

            var feed = await response.Content.ReadFromJsonAsync<StoryFeedResponse>(cancellationToken: ct)
                       ?? throw new InvalidOperationException("Story feed response could not be parsed.");

            if (feed.Items.Count == 0)
            {
                yield break;
            }

            foreach (var item in feed.Items)
            {
                yield return item;
            }

            var nextUrl = feed.Links?.Next?.Href;
            if (string.IsNullOrEmpty(nextUrl) || nextUrl == url)
            {
                yield break;
            }

            url = nextUrl;
        }
    }

    /// <summary>
    /// Fetches comments for one post. Only meaningful for "class"-scoped posts - school-wide
    /// posts have never been observed with commenting enabled, and there's no confirmed URL
    /// pattern for fetching their comments if that assumption ever turns out wrong.
    /// </summary>
    public async Task<List<StoryComment>> GetCommentsAsync(string classId, string postId, CancellationToken ct)
    {
        var url = $"https://home.classdojo.com/api/dojoClass/{Uri.EscapeDataString(classId)}/storyFeed/{Uri.EscapeDataString(postId)}/comments?withStudentCommentsAndLikes=true";

        using var response = await _http.GetAsync(url, ct);

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new ClassDojoAuthException(
                $"ClassDojo rejected the comments request with {(int)response.StatusCode} {response.StatusCode}. The session has likely expired.");
        }

        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<CommentsResponse>(cancellationToken: ct)
                      ?? throw new InvalidOperationException("Comments response could not be parsed.");

        return payload.Items.Where(c => !c.Deleted).ToList();
    }

    public async Task DownloadAttachmentAsync(string url, string destinationPath, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var destination = File.Create(destinationPath);
        await source.CopyToAsync(destination, ct);
    }

    public void Dispose() => _http.Dispose();
}
