namespace Froglet.LanguageServer;

/// <summary>Command line options accepted by the language server executable.</summary>
public sealed record ServerOptions
{
    /// <summary>Minimum severity written to the log sinks.</summary>
    public ServerLogLevel LogLevel { get; init; } = ServerLogLevel.Information;

    /// <summary>Optional log file path. Records always go to standard error as well.</summary>
    public string? LogFile { get; init; }

    /// <summary>Folders of language packages to load beside the shipped ones (<c>--languages</c>, repeatable).</summary>
    public IReadOnlyList<string> LanguageFolders { get; init; } = [];

    /// <summary>Set when <c>--help</c> or <c>--version</c> was requested.</summary>
    public bool ShowHelp { get; init; }

    public bool ShowVersion { get; init; }

    /// <summary>Non-empty when parsing failed; the message is meant for a human.</summary>
    public string? Error { get; init; }

    public static ServerOptions Parse(IReadOnlyList<string> args)
    {
        ServerLogLevel logLevel = ServerLogLevel.Information;
        string? logFile = null;
        List<string> languageFolders = [];

        for (int index = 0; index < args.Count; index++)
        {
            string argument = args[index];
            switch (argument)
            {
                // Accepted and ignored: this server only speaks stdio, but editors pass the
                // flag by convention and refusing it would be gratuitous.
                case "--stdio":
                    break;

                case "--help" or "-h":
                    return new ServerOptions { ShowHelp = true };

                case "--version":
                    return new ServerOptions { ShowVersion = true };

                case "--log-level":
                    if (index + 1 >= args.Count)
                        return new ServerOptions { Error = "--log-level expects a value" };
                    if (!TryParseLogLevel(args[++index], out logLevel))
                        return new ServerOptions { Error = $"unknown log level '{args[index]}'" };
                    break;

                case "--languages":
                    if (index + 1 >= args.Count)
                        return new ServerOptions { Error = "--languages expects a folder" };
                    languageFolders.Add(args[++index]);
                    break;

                case "--log-file":
                    if (index + 1 >= args.Count)
                        return new ServerOptions { Error = "--log-file expects a path" };
                    logFile = args[++index];
                    break;

                default:
                    if (argument.StartsWith("--log-level=", StringComparison.Ordinal))
                    {
                        if (!TryParseLogLevel(argument["--log-level=".Length..], out logLevel))
                            return new ServerOptions { Error = $"unknown log level '{argument}'" };
                        break;
                    }

                    if (argument.StartsWith("--log-file=", StringComparison.Ordinal))
                    {
                        logFile = argument["--log-file=".Length..];
                        break;
                    }

                    return new ServerOptions { Error = $"unknown option '{argument}'" };
            }
        }

        return new ServerOptions { LogLevel = logLevel, LogFile = logFile, LanguageFolders = languageFolders };
    }

    private static bool TryParseLogLevel(string value, out ServerLogLevel level) =>
        Enum.TryParse(value, ignoreCase: true, out level);

    public const string HelpText = """
        froglet-lsp — Froglet language server (LSP over stdio)

        Usage:
          FrogletLanguageServer [options]

        Options:
          --stdio              Speak LSP on stdin/stdout (default, accepted for compatibility)
          --log-level <level>  trace | debug | information | warning | error | none
          --log-file <path>    Append log records to this file as well as standard error
          --languages <folder> Load the language packages in this folder too (repeatable;
                               also FROGLET_LANGUAGES, separated like PATH)
          --version            Print the server version and exit
          --help               Print this help and exit

        Standard output carries the protocol; diagnostics for humans go to standard error.
        """;
}
