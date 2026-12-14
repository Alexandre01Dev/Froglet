namespace Froglet.Cli;

/// <summary>A wrong command line; the message is shown to the user.</summary>
internal sealed class CliUsageException(string message) : Exception(message);

/// <summary>
/// The command line: a command, its positional arguments, and <c>--option value</c> / <c>--flag</c>
/// pairs anywhere after it. Options taking a value are declared here so a typo is an error.
/// </summary>
internal sealed class CliArguments
{
    private static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal)
    {
        "registry", "token", "read-token", "scope", "packages", "root", "port", "host", "max-instructions", "entry", "server-command", "template",
        "output", "native-out", "name", "hybrid-profile", "pgo-generate", "pgo-use", "cc", "cxx", "cargo", "target", "extension", "stack-depth", "seconds", "malloc", "page-reset", "moss-classes", "key", "label",
        "page",
        "from", "only", "owner", "tiers",
        "kind", "targets", "platforms", "forbid", "license", "description", "to", "open", "expect-integrity", "base-dir",
        // frog build --java (Cli.BuildJava.cs).
        "java-package", "class", "engine", "java-release", "embed-native",
        // frog build --python (Cli.BuildPython.cs).
        "python-package", "wheel-version"
    };

    /// <summary>Options that may appear several times, kept in command-line order: <c>--invoke e --arg v</c>.</summary>
    private static readonly HashSet<string> RepeatableOptions = new(StringComparer.Ordinal)
    {
        "invoke", "arg", "allow-capability", "dep", "as", "allow-native-tool", "accept"
    };

    private static readonly HashSet<string> FlagOptions = new(StringComparer.Ordinal)
    {
        "plain", "no-color", "help", "version", "frozen", "dry-run", "lib", "showcase-frames", "vm", "il", "native", "ccmel", "force", "json",
        "allow-new", "allow-native", "static", "shared", "from-source", "prebuilt", "allow-network-build", "list", "tracy", "tracy-wait",
        "no-sign", "no-source", "undo", "allow-signer-change", "print-native-files", "all", "mod", "package", "strip",
        "yes", "self", "recursive", "check", "map", "no-install", "offline", "shim", "prune", "no-packages", "syntax-only",
        "ui", "no-ui", "wizard", "gui", "advanced", "from-json", "dev", "accept-findings",
        "no-open", "catalog", "ides", "trust-generator", "trusted-form", "no-pond",
        // frog build --bytecode (Cli.BuildBytecode.cs).
        "bytecode",
        // frog build --java (Cli.BuildJava.cs).
        "java",
        // frog build --python (Cli.BuildPython.cs).
        "python",
        // frog run/build --native --hybrid, and its optional LLVM tier --llvm-jit (HybridBuild.cs).
        "hybrid", "llvm-jit",
        // frog run --native --llvm: functions FletLlvm compiles are built from its IR, the rest from C (HybridBuild.cs).
        "llvm",
        // frog tier --serve (Cli.Tier.cs).
        "serve",
        // frog add: the answer to a library's recommended syntax (Cli.Syntax.cs).
        "syntax", "no-syntax"
    };

    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    public string? Command { get; private set; }

    public List<string> Positionals { get; } = [];

    /// <summary>Arguments after <c>--</c>, passed through untouched (to <c>frog run</c>).</summary>
    public List<string> Passthrough { get; } = [];

    /// <summary>Every repeatable option, in the order given.</summary>
    public List<(string Name, string Value)> Repeated { get; } = [];

    public bool Flag(string name) => _flags.Contains(name);

    public string? Value(string name) => _values.GetValueOrDefault(name);

    /// <summary>
    /// The words after <c>bind</c>, untouched: <c>frog bind</c> takes compiler-style options (<c>-I</c>, <c>-D</c>) and
    /// a <c>--lib</c> with a value, so it reads its own command line (Cli.Bind).
    /// </summary>
    public List<string> BindArguments { get; } = [];

    public static CliArguments Parse(string[] args)
    {
        CliArguments result = new();
        if (args.Length > 0 && args[0] == "bind")
        {
            result.Command = "bind";
            result.BindArguments.AddRange(args[1..]);
            if (args.Skip(1).Any(argument => argument is "--help" or "-h"))
                result._flags.Add("help");
            if (args.Skip(1).Any(argument => argument is "--plain" or "--no-color"))
                result._flags.Add("plain");
            return result;
        }
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument == "--")
            {
                result.Passthrough.AddRange(args[(index + 1)..]);
                break;
            }
            if (argument is "-h")
            {
                result._flags.Add("help");
                continue;
            }
            if (argument is "-y")
            {
                result._flags.Add("yes");
                continue;
            }
            if (argument is "-v" or "-V")
            {
                result._flags.Add("version");
                continue;
            }
            // -o is --output, the folder frog build writes to.
            if (argument == "-o")
            {
                string? folder = index + 1 < args.Length ? args[++index] : null;
                if (string.IsNullOrEmpty(folder))
                    throw new CliUsageException("option -o needs a value.");
                result._values["output"] = folder;
                continue;
            }
            if (argument.StartsWith("--", StringComparison.Ordinal) && argument.Length > 2)
            {
                string name = argument[2..];
                string? inline = null;
                int equals = name.IndexOf('=');
                if (equals >= 0)
                {
                    inline = name[(equals + 1)..];
                    name = name[..equals];
                }
                if (RepeatableOptions.Contains(name))
                {
                    // An --arg may be empty or look like an option (--arg -1): the next word is its value.
                    string? value = inline ?? (index + 1 < args.Length ? args[++index] : null);
                    if (value is null || (name != "arg" && value.Length == 0))
                        throw new CliUsageException($"option --{name} needs a value.");
                    result.Repeated.Add((name, value));
                    continue;
                }
                if (ValueOptions.Contains(name))
                {
                    string? value = inline ?? (index + 1 < args.Length ? args[++index] : null);
                    if (string.IsNullOrEmpty(value))
                        throw new CliUsageException($"option --{name} needs a value.");
                    result._values[name] = value;
                    continue;
                }
                if (FlagOptions.Contains(name) && inline is null)
                {
                    result._flags.Add(name);
                    continue;
                }
                throw new CliUsageException($"unknown option '{argument}'.");
            }
            if (argument.StartsWith('-') && argument.Length > 1 && !char.IsDigit(argument[1]))
                throw new CliUsageException($"unknown option '{argument}'.");

            if (result.Command is null)
                result.Command = argument;
            else
                result.Positionals.Add(argument);
            // frog x <command> [args…]: what follows the command is the tool's, word for word, never frog's options.
            if (result.Command == "x" && result.Positionals.Count == 1)
            {
                result.Passthrough.AddRange(args[(index + 1)..]);
                break;
            }
        }
        return result;
    }
}
