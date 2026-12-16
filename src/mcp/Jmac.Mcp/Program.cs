using System.Globalization;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Infrastructure;
using Jmac.Desktop.Infrastructure.Data;
using Jmac.Mcp;
using Jmac.Mcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

// stdout carries the protocol only: anything else written there breaks the client's messages, so logs go to stderr (which
// the client shows) and to a file next to the desktop app's logs.
if (!ServerArguments.TryParse(args, out var arguments, out var error))
{
    await Console.Error.WriteLineAsync(error);
    return 2;
}

var dataDirectory = arguments.DataDirectory ?? DesktopPaths.CurrentDataDirectory();
// Checked before anything is opened there: a private copy of the data is old, and changes saved in it never reach the app.
var redirected = RedirectedFiles.IsRedirected(dataDirectory);
if (arguments.IsExtension && !redirected && await InstalledServer.RunAsync(dataDirectory) is { } exitCode)
{
    return exitCode;
}

var location = new LocalDataLocation(
    dataDirectory, !redirected && File.Exists(Path.Combine(dataDirectory, DesktopInfrastructure.DatabaseFileName)), redirected);

var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { Args = [] });
builder.Logging.AddConsole(console => console.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Information);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
if (location.Available)
{
    Log.Logger = new LoggerConfiguration()
        .MinimumLevel.Information()
        .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
        .WriteTo.File(Path.Combine(dataDirectory, "logs", "mcp-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7, formatProvider: CultureInfo.InvariantCulture)
        .CreateLogger();
    builder.Logging.AddSerilog(Log.Logger, dispose: true);

    // The desktop app's data services; nothing is registered without its data, so no empty database is made in a wrong folder.
    // The account's server and sign-in come from the desktop app (without them the server works on the local data only).
    var connection = SharedConnection.Read(dataDirectory);
    var options = new DesktopOptions { DataDirectory = dataDirectory };
    if (connection is not null)
    {
        options.ApiBaseUrl = connection.ApiBaseUrl;
    }

    builder.Services.AddDesktopInfrastructure(options);
}

builder.Services.AddJmacTools(location);
builder.Services
    .AddMcpServer(server =>
    {
        server.ServerInfo = new() { Name = JmacMcp.ServerName, Title = "JustMakeAwsomeCv", Version = ServerArguments.Version };
        server.ServerInstructions = JmacMcp.Instructions;
    })
    .WithStdioServerTransport()
    .WithJmacTools();

var host = builder.Build();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Jmac.Mcp");
if (location.Available)
{
    try
    {
        // The same migrations as the desktop app (they ship together): a newer server finds the database it expects.
        await host.Services.MigrateLocalDatabaseAsync(CancellationToken.None);

        // The prompts speak the desktop app's language.
        var settings = await host.Services.GetRequiredService<SettingsService>().LoadAsync(CancellationToken.None);
        host.Services.GetRequiredService<PromptLanguage>().Use(settings.Culture(CultureInfo.CurrentUICulture));
        ServerLog.Started(logger, dataDirectory);
    }
    catch (Exception exception) when (exception is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or IOException or UnauthorizedAccessException)
    {
        // A damaged or unreadable database: the server still answers, and every tool says what happened.
        location.Fail(exception is Microsoft.Data.Sqlite.SqliteException sqlite ? $"SQLite error {sqlite.SqliteErrorCode}" : exception.GetType().Name);
        ServerLog.DatabaseFailed(logger, dataDirectory, exception);
    }
}
else if (redirected)
{
    ServerLog.Redirected(logger, dataDirectory);
}
else
{
    ServerLog.NoData(logger, dataDirectory);
}

await host.RunAsync();
return 0;
