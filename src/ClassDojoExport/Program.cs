using ClassDojoExport.Commands;
using Spectre.Console.Cli;

var app = new CommandApp();
app.Configure(config =>
{
    config.SetApplicationName("classdojo-export");

    config.AddCommand<ExportMultimediaCommand>("export-multimedia")
        .WithDescription("Downloads all media and post metadata from a student's ClassDojo story feed.")
        .WithExample("export-multimedia", "abc123studentId", "C:\\exports\\alex");
});

return await app.RunAsync(args);
