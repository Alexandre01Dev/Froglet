using System.Globalization;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.ProjectSystem;
using Froglet.Text;

namespace Froglet.Packages.Mods;

/// <summary>Whether a game asks mods to be signed.</summary>
public enum FrogModSignatureRule
{
    /// <summary>Signatures are not read: provenance does not matter to this game.</summary>
    Off,

    /// <summary>The default: an unsigned mod loads, a signed one loads only if its signature holds.</summary>
    Optional,

    /// <summary>Only a mod whose signature holds loads (from a trusted key, when the game lists any).</summary>
    Required
}

/// <summary>How a mod's code runs (FROGLET_SPEC.md §15.9.5).</summary>
public enum FrogModRunner
{
    /// <summary>The virtual machine: everywhere, at once, the reference the other two are checked against.</summary>
    Vm,

    /// <summary>WebAssembly in the game's runtime: confined by the runtime, fast to start.</summary>
    Wasm,

    /// <summary>C compiled on the machine that runs the mod, cached by mod digest, compiler and target.</summary>
    Native
}

/// <summary>
/// What a game allows its mods: the one place a game configures modding, as <c>mods</c> lines of its
/// <c>froglet.fletproj</c> (or of any text file read with <see cref="Parse"/>). Every value has a safe default:
/// mods call only the standard library, run on the virtual machine, and have no capability.
/// </summary>
/// <remarks>
/// <code>
/// mods game ecole_ace 1.4.0              # the game and the version of its API mods are checked against
/// mods allow game.world game.ui          # the native modules mods may call ('std' always may)
/// mods signatures required               # off | optional (default) | required
/// mods trust ed25519:4f1c…               # keys whose signatures are accepted (any valid one when none is listed)
/// mods run server=native client=wasm fallback=vm
/// mods limit archive=64MiB unpacked=256MiB files=4096 code=16MiB instructions=10000000
/// </code>
/// A module that declares a capability (network, files, processes, environment, ffi) is never allowed, whatever
/// these lines say: a mod reaches the world through the game's API only.
/// </remarks>
public sealed record FrogModPolicy
{
    public const string Keyword = "mods";

    /// <summary>FLET6020: a <c>mods</c> line that cannot be read.</summary>
    public const string LineCode = "FLET6020";

    public static FrogModPolicy Default { get; } = new();

    /// <summary>The game's name, which a mod's manifest must name too; null accepts any.</summary>
    public string? Game { get; init; }

    /// <summary>The version of the game's API, which must satisfy the range a mod's manifest asks for.</summary>
    public FletSemanticVersion? ApiVersion { get; init; }

    /// <summary>The native modules mods may call. 'std' is always among them.</summary>
    public IReadOnlyList<string> AllowedModules { get; init; } = ["std"];

    public FrogModSignatureRule Signatures { get; init; } = FrogModSignatureRule.Optional;

    /// <summary>Key ids (<c>ed25519:…</c>) whose signatures are accepted; empty accepts any valid signature.</summary>
    public IReadOnlyList<string> TrustedKeys { get; init; } = [];

    public FrogModRunner Server { get; init; } = FrogModRunner.Vm;

    public FrogModRunner Client { get; init; } = FrogModRunner.Vm;

    /// <summary>Whether a mod the chosen runner cannot take (no compiler, a lowering it refuses) runs on the VM.</summary>
    public bool FallbackToVm { get; init; } = true;

    public long MaxArchiveBytes { get; init; } = 64L << 20;

    public long MaxUnpackedBytes { get; init; } = 256L << 20;

    public int MaxFiles { get; init; } = 4096;

    public long MaxCodeBytes { get; init; } = 16L << 20;

    /// <summary>The most instructions one call into a mod may run on the VM before it is stopped.</summary>
    public long InstructionBudget { get; init; } = 10_000_000;

    /// <summary>
    /// The longest one run of a mod compiled natively (or to WebAssembly) may take, where no instruction is counted:
    /// past it, its process is ended.
    /// </summary>
    public TimeSpan TimeLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The memory a native mod's process may take (its address space on Linux and macOS, what it commits on
    /// Windows); past it, allocations fail.
    /// </summary>
    public long MaxMemoryBytes { get; init; } = 1L << 30;

    /// <summary>
    /// How many calls to game functions that return nothing a native mod may queue before it sends them and waits
    /// (<c>limit batch=</c>). A queued call's error reaches the mod when the batch is sent, at the latest at its next
    /// call that returns a value, its next print or its end; 1 sends every call at once, as the VM makes it.
    /// </summary>
    public int HostCallBatch { get; init; } = 256;

    /// <summary>The policy of the <c>mods</c> lines of <paramref name="text"/> (other lines are ignored).</summary>
    public static FrogModPolicy Parse(string text, out IReadOnlyList<string> errors)
    {
        List<FletManifestDirective> directives = [];
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        int offset = 0;
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            int comment = line.IndexOf('#');
            string content = (comment >= 0 ? line[..comment] : line).TrimEnd().TrimEnd(';');
            List<FletManifestToken> tokens = [];
            int position = 0;
            while (position < content.Length)
            {
                while (position < content.Length && char.IsWhiteSpace(content[position]))
                    position++;
                int start = position;
                while (position < content.Length && !char.IsWhiteSpace(content[position]))
                    position++;
                if (position > start)
                    tokens.Add(new FletManifestToken(content[start..position], new TextSpan(offset + start, position - start)));
            }
            if (tokens.Count > 0 && tokens[0].Text == Keyword)
                directives.Add(new FletManifestDirective(Keyword, index + 1, tokens, new TextSpan(offset, content.Length)));
            offset += line.Length + 1;
        }
        List<FletProviderDiagnostic> diagnostics = [];
        FrogModPolicy policy = FromDirectives(directives, diagnostics);
        errors = diagnostics.Select(diagnostic => diagnostic.Message).ToArray();
        return policy;
    }

    internal static FrogModPolicy FromDirectives(IReadOnlyList<FletManifestDirective> directives, List<FletProviderDiagnostic> diagnostics)
    {
        FrogModPolicy policy = new();
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (FletManifestDirective directive in directives)
        {
            IReadOnlyList<FletManifestToken> words = directive.Arguments;
            void Error(string message, TextSpan? span = null) => diagnostics.Add(new FletProviderDiagnostic(
                LineCode, $"line {directive.Line}: {message}", span ?? directive.Span));
            if (words.Count == 0)
            {
                Error("'mods' needs a setting: game, allow, signatures, trust, run or limit.");
                continue;
            }
            string setting = words[0].Text;
            if (setting != "allow" && setting != "trust" && !seen.Add(setting))
            {
                Error($"'mods {setting}' appears twice: one line says it.", words[0].Span);
                continue;
            }
            switch (setting)
            {
                case "game":
                    if (words.Count is < 2 or > 3 || !FletPackageMetadata.IsValidName(words[1].Text))
                    {
                        Error("'mods game <name> [api-version]'.");
                        break;
                    }
                    FletSemanticVersion? api = null;
                    if (words.Count == 3 && !FletSemanticVersion.TryParse(words[2].Text, out api))
                    {
                        Error($"'{words[2].Text}' is not a version (1.4.0).", words[2].Span);
                        break;
                    }
                    policy = policy with { Game = words[1].Text, ApiVersion = api };
                    break;
                case "allow":
                    if (words.Count < 2)
                    {
                        Error("'mods allow <module>...' names at least one module.");
                        break;
                    }
                    policy = policy with
                    {
                        AllowedModules = policy.AllowedModules.Concat(words.Skip(1).Select(word => word.Text))
                            .Distinct(StringComparer.Ordinal).ToArray()
                    };
                    break;
                case "signatures":
                    FrogModSignatureRule? rule = words.Count != 2 ? null : words[1].Text switch
                    {
                        "off" => FrogModSignatureRule.Off,
                        "optional" => FrogModSignatureRule.Optional,
                        "required" => FrogModSignatureRule.Required,
                        _ => null
                    };
                    if (rule is null)
                    {
                        Error("'mods signatures off|optional|required'.");
                        break;
                    }
                    policy = policy with { Signatures = rule.Value };
                    break;
                case "trust":
                    List<string> keys = [.. policy.TrustedKeys];
                    foreach (FletManifestToken key in words.Skip(1))
                    {
                        if (!IsKeyId(key.Text))
                            Error($"'{key.Text}' is not a key id (ed25519: and 40 hex digits, as 'frog key show' prints it).", key.Span);
                        else if (!keys.Contains(key.Text))
                            keys.Add(key.Text);
                    }
                    if (words.Count < 2)
                        Error("'mods trust <key-id>...' names at least one key.");
                    policy = policy with { TrustedKeys = keys };
                    break;
                case "run":
                    policy = ParseRun(policy, words.Skip(1).ToArray(), Error);
                    break;
                case "limit":
                    policy = ParseLimits(policy, words.Skip(1).ToArray(), Error);
                    break;
                default:
                    Error($"unknown setting '{setting}': game, allow, signatures, trust, run or limit.", words[0].Span);
                    break;
            }
        }
        if (policy.Signatures == FrogModSignatureRule.Off && policy.TrustedKeys.Count > 0)
            diagnostics.Add(new FletProviderDiagnostic(LineCode, "'mods trust' lists keys and 'mods signatures off' reads none: remove one of the two.", default));
        return policy;
    }

    private static FrogModPolicy ParseRun(FrogModPolicy policy, FletManifestToken[] words, Action<string, TextSpan?> error)
    {
        if (words.Length == 0)
            error("'mods run server=vm|wasm|native client=vm|wasm|native fallback=vm|none'.", null);
        foreach (FletManifestToken word in words)
        {
            string[] parts = word.Text.Split('=', 2);
            if (parts.Length != 2)
            {
                error($"'{word.Text}' is not key=value.", word.Span);
                continue;
            }
            if (parts[0] == "fallback")
            {
                if (parts[1] is "vm" or "none")
                    policy = policy with { FallbackToVm = parts[1] == "vm" };
                else
                    error($"fallback is 'vm' or 'none', not '{parts[1]}'.", word.Span);
                continue;
            }
            FrogModRunner? runner = parts[1] switch
            {
                "vm" => FrogModRunner.Vm,
                "wasm" => FrogModRunner.Wasm,
                "native" => FrogModRunner.Native,
                _ => null
            };
            if (runner is null)
            {
                error($"'{parts[1]}' is not a runner: vm, wasm or native.", word.Span);
                continue;
            }
            switch (parts[0])
            {
                case "server":
                    policy = policy with { Server = runner.Value };
                    break;
                case "client":
                    policy = policy with { Client = runner.Value };
                    break;
                case "all":
                    policy = policy with { Server = runner.Value, Client = runner.Value };
                    break;
                default:
                    error($"'{parts[0]}' is not a side: server, client or all.", word.Span);
                    break;
            }
        }
        return policy;
    }

    private static FrogModPolicy ParseLimits(FrogModPolicy policy, FletManifestToken[] words, Action<string, TextSpan?> error)
    {
        if (words.Length == 0)
            error("'mods limit archive=64MiB unpacked=256MiB files=4096 code=16MiB instructions=10000000'.", null);
        foreach (FletManifestToken word in words)
        {
            string[] parts = word.Text.Split('=', 2);
            if (parts[0] == "time")
            {
                if (parts.Length == 2 && ParseDuration(parts[1]) is { } duration)
                    policy = policy with { TimeLimit = duration };
                else
                    error($"'{word.Text}' is not time=<duration> (30s, 500ms, 2min).", word.Span);
                continue;
            }
            long? value = parts.Length == 2 ? ParseSize(parts[1]) : null;
            if (value is not > 0)
            {
                error($"'{word.Text}' is not name=size (64MiB, 4096).", word.Span);
                continue;
            }
            switch (parts[0])
            {
                case "archive":
                    policy = policy with { MaxArchiveBytes = value.Value };
                    break;
                case "unpacked":
                    policy = policy with { MaxUnpackedBytes = value.Value };
                    break;
                case "files" when value <= int.MaxValue:
                    policy = policy with { MaxFiles = (int)value.Value };
                    break;
                case "code":
                    policy = policy with { MaxCodeBytes = value.Value };
                    break;
                case "instructions":
                    policy = policy with { InstructionBudget = value.Value };
                    break;
                case "memory" when value >= 16L << 20:
                    policy = policy with { MaxMemoryBytes = value.Value };
                    break;
                case "memory":
                    error($"'{word.Text}': a mod's process needs at least 16MiB.", word.Span);
                    break;
                case "batch" when value <= 65536:
                    policy = policy with { HostCallBatch = (int)value.Value };
                    break;
                case "batch":
                    error($"'{word.Text}': a batch holds at most 65536 calls.", word.Span);
                    break;
                default:
                    error($"unknown limit '{parts[0]}': archive, unpacked, files, code, instructions, time, memory or " +
                        "batch.", word.Span);
                    break;
            }
        }
        return policy;
    }

    /// <summary>A count, or a size with KiB, MiB or GiB.</summary>
    internal static long? ParseSize(string text)
    {
        (string number, long unit) = text.EndsWith("GiB", StringComparison.Ordinal) ? (text[..^3], 1L << 30)
            : text.EndsWith("MiB", StringComparison.Ordinal) ? (text[..^3], 1L << 20)
            : text.EndsWith("KiB", StringComparison.Ordinal) ? (text[..^3], 1L << 10)
            : (text, 1L);
        if (!long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out long count) || count > long.MaxValue / unit)
            return null;
        return count * unit;
    }

    /// <summary>A positive duration in ms, s or min, at most a day.</summary>
    internal static TimeSpan? ParseDuration(string text)
    {
        (string number, long unitMs) = text.EndsWith("ms", StringComparison.Ordinal) ? (text[..^2], 1L)
            : text.EndsWith("min", StringComparison.Ordinal) ? (text[..^3], 60_000L)
            : text.EndsWith('s') ? (text[..^1], 1000L)
            : (text, 0L);
        if (unitMs == 0 || !long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out long count) ||
            count == 0 || count > 86_400_000L / unitMs)
            return null;
        return TimeSpan.FromMilliseconds(count * unitMs);
    }

    internal static bool IsKeyId(string text) =>
        text.Length == "ed25519:".Length + 40 && text.StartsWith("ed25519:", StringComparison.Ordinal) &&
        text.AsSpan("ed25519:".Length).IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>The modules mods may call: the listed ones, 'std' always among them.</summary>
    public IReadOnlyCollection<string> ModulesForVerifier() =>
        AllowedModules.Append("std").Distinct(StringComparer.Ordinal).ToArray();
}

/// <summary>Lets a game's <c>froglet.fletproj</c> carry its <c>mods</c> lines (register it with the host builder).</summary>
public sealed class FrogModPolicyDirective : IFletManifestDirectiveProvider
{
    public string Keyword => FrogModPolicy.Keyword;

    public FletManifestDirectiveResult Parse(FletManifestDirectiveContext context, IReadOnlyList<FletManifestDirective> directives)
    {
        List<FletProviderDiagnostic> diagnostics = [];
        FrogModPolicy policy = FrogModPolicy.FromDirectives(directives, diagnostics);
        return new FletManifestDirectiveResult(policy, diagnostics);
    }
}
