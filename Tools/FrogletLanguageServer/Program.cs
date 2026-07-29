using Froglet.LanguageServer;
using Microsoft.Extensions.DependencyInjection;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Server;

ServerOptions options = ServerOptions.Parse(args);

if (options.Error is not null)
{
    Console.Error.WriteLine($"froglet-lsp: {options.Error}");
    Console.Error.WriteLine();
    Console.Error.WriteLine(ServerOptions.HelpText);
    return 2;
}

if (options.ShowHelp)
{
    Console.Error.WriteLine(ServerOptions.HelpText);
    return 0;
}

if (options.ShowVersion)
{
    // Version goes to stdout: it is a normal query, not protocol traffic.
    Console.WriteLine($"{FrogletServerInfo.Name} {FrogletServerInfo.Version}");
    return 0;
}

ServerLog.Configure(options.LogLevel, options.LogFile, writeToStandardError: true);
ServerLog.Information($"{FrogletServerInfo.Name} {FrogletServerInfo.Version} starting on stdio");

try
{
    LanguageServer server = await LanguageServer.From(builder => builder
        .WithInput(Console.OpenStandardInput())
        .WithOutput(Console.OpenStandardOutput())
        .WithServerInfo(new OmniSharp.Extensions.LanguageServer.Protocol.Models.ServerInfo
        {
            Name = FrogletServerInfo.Name,
            Version = FrogletServerInfo.Version,
        })
        .WithServices(services => services.AddSingleton(options))
        .OnInitialize((_, request, _) =>
        {
            ServerLog.Information(
                $"initialize from client '{request.ClientInfo?.Name ?? "<unknown>"}' " +
                $"{request.ClientInfo?.Version ?? string.Empty} rootUri={request.RootUri?.ToString() ?? "<none>"}");
            return Task.CompletedTask;
        })
        .OnInitialized((_, _, _, _) =>
        {
            ServerLog.Information("initialized");
            return Task.CompletedTask;
        })
        .OnStarted((_, _) =>
        {
            ServerLog.Information("server started");
            return Task.CompletedTask;
        }));

    await server.WaitForExit;
    ServerLog.Information("exit");
    return 0;
}
catch (Exception exception)
{
    ServerLog.Error($"fatal: {exception}");
    return 1;
}
finally
{
    ServerLog.Close();
}
