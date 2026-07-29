namespace Froglet.LanguageServer;

/// <summary>
/// Severity of a language server log record, ordered from least to most severe.
/// </summary>
public enum ServerLogLevel
{
    Trace,
    Debug,
    Information,
    Warning,
    Error,
    None,
}

/// <summary>
/// Minimal process-wide logger for the language server.
/// </summary>
/// <remarks>
/// Standard output carries the LSP wire protocol and must never receive anything else,
/// so every record goes to standard error and, optionally, to a log file. The class is a
/// singleton because it is initialised once from the command line before the server starts.
/// </remarks>
public static class ServerLog
{
    private static readonly Lock Gate = new();
    private static StreamWriter? _file;

    /// <summary>Records below this level are dropped.</summary>
    public static ServerLogLevel MinimumLevel { get; private set; } = ServerLogLevel.Information;

    /// <summary>Whether records are mirrored to standard error.</summary>
    public static bool WriteToStandardError { get; private set; } = true;

    /// <summary>
    /// Configures the sinks. Passing a <paramref name="filePath"/> that cannot be opened
    /// degrades to standard error only rather than preventing the server from starting.
    /// </summary>
    public static void Configure(ServerLogLevel minimumLevel, string? filePath, bool writeToStandardError)
    {
        lock (Gate)
        {
            MinimumLevel = minimumLevel;
            WriteToStandardError = writeToStandardError;

            _file?.Dispose();
            _file = null;

            if (string.IsNullOrWhiteSpace(filePath))
                return;

            try
            {
                string? directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                _file = new StreamWriter(
                    new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                {
                    AutoFlush = true,
                };
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Console.Error.WriteLine($"froglet-lsp: cannot open log file '{filePath}': {exception.Message}");
            }
        }
    }

    public static void Trace(string message) => Write(ServerLogLevel.Trace, message);

    public static void Debug(string message) => Write(ServerLogLevel.Debug, message);

    public static void Information(string message) => Write(ServerLogLevel.Information, message);

    public static void Warning(string message) => Write(ServerLogLevel.Warning, message);

    public static void Error(string message) => Write(ServerLogLevel.Error, message);

    public static void Write(ServerLogLevel level, string message)
    {
        if (level < MinimumLevel || MinimumLevel == ServerLogLevel.None)
            return;

        string line = $"[{DateTime.UtcNow:HH:mm:ss.fff}] {level.ToString().ToLowerInvariant(),-11} {message}";

        lock (Gate)
        {
            if (WriteToStandardError)
                Console.Error.WriteLine(line);

            _file?.WriteLine(line);
        }
    }

    /// <summary>Closes the log file, if any. Safe to call more than once.</summary>
    public static void Close()
    {
        lock (Gate)
        {
            _file?.Dispose();
            _file = null;
        }
    }
}
