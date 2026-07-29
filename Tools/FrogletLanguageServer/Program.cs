using Froglet.LanguageServer;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Handlers;
using Microsoft.Extensions.DependencyInjection;
using OmniSharp.Extensions.JsonRpc;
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

DocumentStore documents = new();
DocumentChangeBroker broker = new();
IntrospectionEndpoints introspection = new(documents);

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
        .WithServices(services => services
            .AddSingleton(options)
            .AddSingleton(documents)
            .AddSingleton(broker))
        .WithHandler<DocumentSyncHandler>()
        .OnRequest<IntrospectDocumentParams, IntrospectDocumentResult>(
            IntrospectionEndpoints.DocumentMethod,
            request => Task.FromResult(introspection.Describe(request)))
        .OnInitialize((_, request, _) =>
        {
            ServerLog.Information(
                $"initialize from client '{request.ClientInfo?.Name ?? "<unknown>"}' " +
                $"{request.ClientInfo?.Version ?? string.Empty} rootUri={request.RootUri?.ToString() ?? "<none>"}");

            // Positions stay UTF-16: the protocol layer offers no way to announce anything
            // else, and a server that silently used another encoding would be off by a column
            // on the first accented character. Warn if the client cannot speak it.
            IReadOnlyList<string> offered = request.Capabilities?.General?.PositionEncodings
                ?.Select(encoding => encoding.ToString()).ToArray() ?? [];

            if (offered.Count > 0 && !offered.Contains(PositionEncodingNames.Utf16))
            {
                ServerLog.Warning(
                    $"client offers position encodings [{string.Join(", ", offered)}] but not " +
                    $"'{PositionEncodingNames.Utf16}'; the server uses UTF-16 regardless and " +
                    "columns may be off on non-ASCII text");
            }

            documents.Encoding = PositionEncoding.Utf16;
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
