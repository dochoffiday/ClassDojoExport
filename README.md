# ClassDojoExport

A .NET 10 CLI, distributed as a `dotnet` global tool, for exporting your data
out of ClassDojo. Commands are added incrementally under one base app, e.g.
`classdojo-export export-multimedia`, `classdojo-export export-homepage`
(future).

## Install

```bash
dotnet tool install --global ClassDojoExport
```

(Not published to nuget.org yet — see "Building/testing locally" below to
try it from source in the meantime.)

## Usage

```bash
classdojo-export export-multimedia <student-id> <export-folder>
```

Downloads every image/video attachment from a student's ClassDojo story feed
into `<export-folder>`, plus:

- `post_metadata.json` — one entry per post (sender, class, body text, tags,
  like/comment counts, timestamps, and which local file each attachment was
  saved as).
- `manifest.json` — maps attachment IDs to the file they were saved as, so
  re-running the command later only downloads new posts.

**Finding the student ID**: open `https://home.classdojo.com/#/story/student/{studentId}`
in a browser for the child you want to export — the ID in that URL is what
the command expects.

### Authentication

The first time you run any command, a real Chromium window opens to
ClassDojo's login page (installing Chromium first if needed — a one-time
~150MB download). Log in normally (this handles 2FA/captcha since it's a
real browser), then switch back to the terminal and press Enter. Session
cookies are cached to `%AppData%\ClassDojoExport\session.json` and reused on
future runs until ClassDojo expires them, at which point you'll be prompted
to log in again automatically.

Pass `--force-login` to any command to ignore the cache and log in fresh.

## Building/testing locally

```bash
cd src/ClassDojoExport
dotnet pack -c Release -o ./nupkg
dotnet tool install --global --add-source ./nupkg ClassDojoExport
```

To pick up code changes and try them immediately, use
[`update-and-run.cs`](update-and-run.cs) from the repo root — a file-based
C# program (`dotnet run <file>.cs`, no project needed) that uninstalls,
rebuilds, and reinstalls the global tool, then runs it with whatever
arguments you pass after `--`:

```bash
dotnet run update-and-run.cs -- export-multimedia <student-id> <export-folder>
```

## Notes

- The `storyFeed` JSON schema is inferred from community scripts, not
  official docs, so unrecognized fields are ignored rather than causing
  failures — but ClassDojo could change the shape of the response at any
  time.
- Nothing here is affiliated with or endorsed by ClassDojo. Use only on
  accounts/students you have the right to export data for.
