using Froglet.LanguageServer;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Handlers;
using Froglet.LanguageServer.Language;
using Froglet.LanguageServer.Registry;
using Froglet.LanguageServer.Workspace;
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

// The server never runs inside the folder it analyses. An editor may start it there (JetBrains does), and on Windows
// a process's current directory is one of the places native libraries are searched: a library planted in a cloned
// repository must never be the one the runtime finds. Every path the server handles is absolute; the log file, the
// one relative path it accepts, is resolved first. See Docs/froglet/security.md.
string? logFile = options.LogFile is null ? null : Path.GetFullPath(options.LogFile);
// The language folders given on the command line are relative to where the server was started, like the log file.
string[] languageFolders = options.LanguageFolders.Select(Path.GetFullPath).ToArray();
Directory.SetCurrentDirectory(AppContext.BaseDirectory);

ServerLog.Configure(options.LogLevel, logFile, writeToStandardError: true);
ServerLog.Information($"{FrogletServerInfo.Name} {FrogletServerInfo.Version} starting on stdio");

// The languages and variants the server understands: Editors/Languages (shipped beside it as languages/), the
// configured folders, then the packages of the workspace folders the client's initialize names. That message is read
// here, before the protocol layer builds its handlers, because their document selectors and token legend are fixed
// when they are built (InitializePeek).
ServedLanguages.Registry = ServedLanguages.LoadInitial(
    languageFolders, Environment.GetEnvironmentVariable(ServedLanguages.EnvironmentVariable));
(Stream protocolInput, IReadOnlyList<string> initialRoots) =
    await InitializePeek.ReadAsync(Console.OpenStandardInput());
// Data, never code: a manifest names one of the server's own analyzers.
ServedLanguages.Registry = ServedLanguages.WithWorkspace(ServedLanguages.Registry, initialRoots);
foreach (LanguageRegistryProblem problem in ServedLanguages.Registry.Problems)
    ServerLog.Warning($"language {problem.Path ?? "<unknown>"} refused: {problem.Message}");
ServerLog.Information(
    $"languages: {string.Join(", ", ServedLanguages.Registry.Entries.Select(entry => entry.Id))}" +
    (MossDocumentAnalyzer.IsAvailable ? "" : " (MOSS analysis not in this build)"));

DocumentStore documents = new();
DocumentChangeBroker broker = new();
LanguageAnalyzers? languages = null;
// include "tavern.dlg" as tavern; in a Froglet file: the registry's workbench languages, as frog registers them.
FrogletAnalyzer analyzer = new(builder => WorkbenchDocumentAnalyzer.Configure(builder, ServedLanguages.Registry))
{
    // Each file is compiled for what its name says (name.web.flet for the web target, ...), from the registry.
    OptionsFor = path => languages!.FrogletOptionsFor(path),
    TargetSupport = new WebTargetSupport(),
};
languages = new LanguageAnalyzers(analyzer);
// The cold start (contracts discovered from the workspace, their host, the parser and compiler JIT) runs while the
// protocol layer is built, and initialize answers only once it is done: the client opens nothing before that answer,
// so the first analysis of the session is a warm one.
Task warmUp = Task.Run(() => analyzer.WarmUp(initialRoots.Count > 0 ? initialRoots[0] : null));
AnalysisStatistics statistics = new();
RequestContext requestContext = new(documents, analyzer, languages);
WorkspaceIndex workspaceIndex = new(documents);
IntrospectionEndpoints introspection = new(documents, statistics);

try
{
    LanguageServer server = await LanguageServer.From(builder => builder
        .WithInput(protocolInput)
        .WithOutput(Console.OpenStandardOutput())
        .WithServerInfo(new OmniSharp.Extensions.LanguageServer.Protocol.Models.ServerInfo
        {
            Name = FrogletServerInfo.Name,
            Version = FrogletServerInfo.Version,
        })
        .WithServices(services => services
            .AddSingleton(options)
            .AddSingleton(documents)
            .AddSingleton(broker)
            .AddSingleton(analyzer)
            .AddSingleton(languages)
            .AddSingleton(requestContext)
            .AddSingleton(workspaceIndex)
            .AddSingleton(new Froglet.LanguageServer.Engine.NativeContractLocator())
            .AddSingleton<NativeNavigator>()
            // Resolved lazily so language features build the library index only if requested.
            .AddSingleton(provider => new LanguageFeatures(
                provider.GetRequiredService<FrogletAnalyzer>().Library))
            .AddSingleton(provider => provider.GetRequiredService<FrogletAnalyzer>().Engine))
        .WithHandler<DocumentSyncHandler>()
        .WithHandler<CompletionRequestHandler>()
        .WithHandler<HoverRequestHandler>()
        .WithHandler<DefinitionRequestHandler>()
        .WithHandler<TypeDefinitionRequestHandler>()
        .WithHandler<DocumentSymbolRequestHandler>()
        .WithHandler<SemanticTokensRequestHandler>()
        .WithHandler<ReferencesRequestHandler>()
        .WithHandler<RenameRequestHandler>()
        .WithHandler<FoldingRangeRequestHandler>()
        .WithHandler<SignatureHelpRequestHandler>()
        .WithHandler<CodeActionRequestHandler>()
        .OnRequest<IntrospectDocumentParams, IntrospectDocumentResult>(
            IntrospectionEndpoints.DocumentMethod,
            request => Task.FromResult(introspection.Describe(request)))
        .OnRequest<IntrospectAnalysisParams, IntrospectAnalysisResult>(
            IntrospectionEndpoints.AnalysisMethod,
            request => Task.FromResult(introspection.DescribeAnalysis(request)))
        .OnRequest<ContractAccessParams, ContractAccessResult>(
            ContractAccessEndpoint.Method,
            request => Task.FromResult(ContractAccessEndpoint.Describe(request)))
        .OnRequest<DocumentLanguageParams, DocumentLanguageResult>(
            "froglet/documentLanguage",
            request => Task.FromResult(DocumentLanguageResult.Resolve(ServedLanguages.Registry, request.Uri)))
        .OnRequest<LanguagesParams, LanguagesResult>(
            LanguagesEndpoint.Method,
            _ => Task.FromResult(LanguagesEndpoint.Describe(ServedLanguages.Registry, SemanticTokensRequestHandler.Legend())))
        .OnInitialize(async (_, request, cancellationToken) =>
        {
            ServerLog.Information(
                $"initialize from client '{request.ClientInfo?.Name ?? "<unknown>"}' " +
                $"{request.ClientInfo?.Version ?? string.Empty} rootUri={request.RootUri?.ToString() ?? "<none>"}");

            // Positions stay UTF-16: the protocol layer offers no way to announce anything
            // else, and a server that silently used another encoding would be off by a column
            // on the first accented character. Warn if the client cannot speak it.
            string[] offered = request.Capabilities?.General?.PositionEncodings
                ?.Select(encoding => encoding.ToString()).ToArray() ?? [];

            if (offered.Length > 0 && !offered.Contains(PositionEncodingNames.Utf16))
            {
                ServerLog.Warning(
                    $"client offers position encodings [{string.Join(", ", offered)}] but not " +
                    $"'{PositionEncodingNames.Utf16}'; the server uses UTF-16 regardless and " +
                    "columns may be off on non-ASCII text");
            }

            documents.Encoding = PositionEncoding.Utf16;

            // The folders the editor opened: where find-references looks when it starts from a contract that
            // lives outside every project, bundled beside this server.
            List<string> roots = [];
            foreach (OmniSharp.Extensions.LanguageServer.Protocol.Models.WorkspaceFolder folder in
                     request.WorkspaceFolders ?? [])
            {
                roots.Add(folder.Uri.GetFileSystemPath());
            }

            if (roots.Count == 0 && request.RootUri is { } rootUri)
                roots.Add(rootUri.GetFileSystemPath());

            workspaceIndex.WorkspaceRoots = roots;
            // The workspace's language packages were loaded from this same message before the server was built.
            await warmUp.WaitAsync(cancellationToken);
        })
        .OnInitialized((_, _, response, _) =>
        {
            // Tells clients they may ask which documents to open read-only (froglet/contractAccess).
            response.Capabilities.Experimental ??= new Dictionary<string, Newtonsoft.Json.Linq.JToken>();
            response.Capabilities.Experimental[ContractAccessEndpoint.Capability] = true;
            // Tells clients they may ask for the language registry (froglet/languages).
            response.Capabilities.Experimental[LanguagesEndpoint.Capability] = true;
            response.Capabilities.Experimental["frogletDocumentLanguage"] = true;

            ServerLog.Information("initialized");
            return Task.CompletedTask;
        })
        .OnStarted((_, _) =>
        {
            ServerLog.Information("server started");
            return Task.CompletedTask;
        }));

    // Wired after construction on purpose: publishing needs the finished server, and the
    // sync handler that feeds it was built before the server existed. The broker is the seam.
    await using DiagnosticsPublisher publisher = new(server, documents);
    await using AnalysisScheduler scheduler = new(languages, statistics, publisher.PublishAsync);

    Task ScheduleCurrentSnapshotAsync(TextDocumentState document)
    {
        if (!ReferenceEquals(documents.TryGet(document.Uri), document))
        {
            ServerLog.Debug(
                $"skipping superseded document event for {document.FilePath} v{document.Version}");
            return Task.CompletedTask;
        }

        scheduler.Schedule(document);
        return Task.CompletedTask;
    }

    broker.Attach(
        (document, _) => ScheduleCurrentSnapshotAsync(document),
        (document, _) => ScheduleCurrentSnapshotAsync(document),
        (document, _) =>
        {
            scheduler.Cancel(document.Uri);
            return publisher.ClearAsync(document);
        });

    await server.WaitForExit;
    await broker.WaitForIdleAsync();
    await scheduler.WaitForIdleAsync();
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
