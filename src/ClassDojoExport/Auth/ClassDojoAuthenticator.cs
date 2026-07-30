using Microsoft.Playwright;
using Spectre.Console;

namespace ClassDojoExport.Auth;

public sealed class ClassDojoAuthenticator
{
    private const string LoginUrl = "https://home.classdojo.com/#/login";

    public const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

    /// <summary>
    /// Returns cookies for an authenticated session. Reuses the cached session unless
    /// it's missing/expired or <paramref name="forceLogin"/> is set, in which case it
    /// opens a browser for an interactive login.
    /// </summary>
    public async Task<List<CachedCookie>> GetSessionCookiesAsync(bool forceLogin, CancellationToken ct)
    {
        if (!forceLogin)
        {
            var cached = SessionCache.TryLoad();
            if (cached is not null && cached.Cookies.Count > 0 && !cached.HasExpiredCookie(DateTimeOffset.UtcNow))
            {
                return cached.Cookies;
            }
        }

        var fresh = await InteractiveLoginAsync(ct);
        return fresh.Cookies;
    }

    private static async Task<SessionCache> InteractiveLoginAsync(CancellationToken ct)
    {
        AnsiConsole.MarkupLine("[yellow]Opening a browser window for ClassDojo login...[/]");

        using var playwright = await Playwright.CreateAsync();
        var browser = await LaunchChromiumAsync(playwright);

        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            UserAgent = UserAgent,
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(LoginUrl);

        AnsiConsole.MarkupLine("[yellow]Log in to ClassDojo in the opened browser window.[/]");
        AnsiConsole.MarkupLine(
            "[yellow]Once you can see your story feed, come back here and press [bold]Enter[/] to continue.[/]");
        await Task.Run(() => Console.ReadLine(), ct);

        var cookies = await context.CookiesAsync();
        var relevant = cookies
            .Where(c => c.Domain.Contains("classdojo.com", StringComparison.OrdinalIgnoreCase))
            .Select(c => new CachedCookie
            {
                Name = c.Name,
                Value = c.Value,
                Domain = c.Domain,
                Path = c.Path,
                Expires = c.Expires,
            })
            .ToList();

        await browser.CloseAsync();

        if (relevant.Count == 0)
        {
            throw new InvalidOperationException(
                "No ClassDojo cookies were captured. Make sure you actually logged in before pressing Enter.");
        }

        var cache = new SessionCache { SavedAtUtc = DateTimeOffset.UtcNow, Cookies = relevant };
        cache.Save();
        AnsiConsole.MarkupLine("[green]Login captured and cached for future runs.[/]");
        return cache;
    }

    /// <summary>
    /// Launches Chromium, triggering a one-time Playwright browser install first if it isn't
    /// already present (as happens the first time someone runs this after installing the tool
    /// via NuGet - there's no supported package-install hook to do this ahead of time).
    /// </summary>
    private static async Task<IBrowser> LaunchChromiumAsync(IPlaywright playwright)
    {
        try
        {
            return await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = false });
        }
        catch (PlaywrightException)
        {
            AnsiConsole.MarkupLine("[yellow]Setting up the browser used for login (one-time, ~150MB download)...[/]");
            var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
            if (exitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Failed to install the Chromium browser Playwright needs (exit code {exitCode}). " +
                    "Try running 'playwright install chromium' manually.");
            }

            return await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = false });
        }
    }
}
