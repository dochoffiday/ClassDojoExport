// Rebuilds ClassDojoExport, reinstalls it as the global `classdojo-export` tool, then runs it
// with whatever arguments you pass after `--`. Useful during development so code changes
// actually take effect before you try them.
//
// Usage: dotnet run update-and-run.cs -- export-multimedia <student-id> <export-folder>

using System.Diagnostics;
using System.Runtime.CompilerServices;

var repoRoot = ScriptDir();
var projectDir = Path.Combine(repoRoot, "src", "ClassDojoExport");
var nupkgDir = Path.Combine(projectDir, "nupkg");

Run(projectDir, ignoreFailure: true, "dotnet", "tool", "uninstall", "--global", "ClassDojoExport");

if (Directory.Exists(nupkgDir))
{
    Directory.Delete(nupkgDir, recursive: true);
}

Run(projectDir, ignoreFailure: false, "dotnet", "pack", "-c", "Release", "-o", "./nupkg");
Run(projectDir, ignoreFailure: false, "dotnet", "tool", "install", "--global", "--add-source", "./nupkg", "ClassDojoExport");

Console.WriteLine();
Console.WriteLine("Rebuilt and reinstalled classdojo-export. Running it now...");
Console.WriteLine();

Run(repoRoot, ignoreFailure: false, "classdojo-export", args);

static string ScriptDir([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

static void Run(string workingDirectory, bool ignoreFailure, string fileName, params string[] arguments)
{
    var psi = new ProcessStartInfo(fileName)
    {
        WorkingDirectory = workingDirectory,
        UseShellExecute = false,
    };

    foreach (var arg in arguments)
    {
        psi.ArgumentList.Add(arg);
    }

    using var process = Process.Start(psi)!;
    process.WaitForExit();

    if (process.ExitCode != 0 && !ignoreFailure)
    {
        Environment.Exit(process.ExitCode);
    }
}
