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
/// What a game allows its mods: the one place a game configures modding, as the <c>mods</c> block of its
/// <c>project.pad</c>, or the <c>mods</c> lines of a legacy <c>froglet.fletproj</c> (or of any text read with
/// <see cref="Parse"/>). Every value has a safe default: mods call only the standard library, run on the virtual
/// machine, and have no capability.
/// </summary>
/// <remarks>
/// <code>
/// project ecole_ace {
///     mods {
///         game = ecole_ace                 // the game mods name in their manifest
///         api = "1.4.0"                    // the version of its API mods are checked against
///         allow = [game.world, game.ui]    // the native modules mods may call ('std' always may)
///         signatures = required            // off | optional (default) | required
///         trust = ["ed25519:4f1c…"]        // keys whose signatures are accepted (any valid one when none is listed)
///         server = native                  // vm (default) | wasm | native; client the same
///         fallback = vm                    // vm (default) | none: where a mod the runner cannot take runs
///         archive = "64MiB"                // and unpacked, files, code, instructions, time, memory, batch
///     }
/// }
/// </code>
/// The legacy lines say the same: <c>mods game ecole_ace 1.4.0</c>, <c>mods allow game.world game.ui</c>,
/// <c>mods run server=native client=wasm fallback=vm</c>, <c>mods limit archive=64MiB files=4096</c>. Each setting is
/// said once, whichever form says it; <c>allow</c> and <c>trust</c> add up.
/// A module that declares a capability (network, files, processes, environment, ffi) is never allowed, whatever
/// these settings say: a mod reaches the world through the game's API only.
/// </remarks>
public sealed record FrogModPolicy
{
    public const string Keyword = "mods";

    /// <summary>FLET6020: a <c>mods</c> setting (or a <c>mod</c> setting of a mod's manifest) that cannot be read.</summary>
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

    /// <summary>
    /// The policy of <paramref name="text"/>: the <c>mods</c> block of a manifest in the block format (the whole
    /// manifest is read, and its errors are returned too, the safe defaults with them), else its <c>mods</c> lines
    /// (other lines are ignored).
    /// </summary>
    public static FrogModPolicy Parse(string text, out IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (FletManifestSyntax.IsBlock(text))
        {
            FletProjectManifestResult result = FletProjectManifest.Parse(text, FletProjectManifest.DefaultFileName,
                [new FrogModPolicyDirective()]);
            errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.Message).ToArray();
            return result.Manifest?.TryGetDirective(Keyword, out FrogModPolicy? read) == true && read is not null
                ? read
                : Default;
        }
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
                    FletSemanticVersion? api = policy.ApiVersion;
                    if (words.Count == 3 && !FletSemanticVersion.TryParse(words[2].Text, out api))
                    {
                        Error($"'{words[2].Text}' is not a version (1.4.0).", words[2].Span);
                        break;
                    }
                    if (words.Count == 3 && !seen.Add("api"))
                    {
                        Error("the API version appears twice: 'mods game' and 'mods api' both give it.", words[2].Span);
                        break;
                    }
                    policy = policy with { Game = words[1].Text, ApiVersion = api };
                    break;
                case "api":
                    if (words.Count != 2 || !FletSemanticVersion.TryParse(words[1].Text, out FletSemanticVersion? version))
                    {
                        Error("'mods api <version>' (1.4.0).", words.Count == 2 ? words[1].Span : null);
                        break;
                    }
                    policy = policy with { ApiVersion = version };
                    break;
                case "server" or "client" or "fallback":
                    if (words.Count != 2)
                    {
                        Error(setting == "fallback" ? "'fallback = vm|none'." : $"'{setting} = vm|wasm|native'.");
                        break;
                    }
                    policy = ApplyRun(policy, setting, words[1].Text, words[1].Span, Error, seen: null);
                    break;
                case "archive" or "unpacked" or "files" or "code" or "instructions" or "time" or "memory" or "batch":
                    if (words.Count != 2)
                    {
                        Error($"'{setting} = <value>' takes one value.");
                        break;
                    }
                    policy = ApplyLimit(policy, setting, words[1].Text, " = ", words[1].Span, Error);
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
                    policy = ParseRun(policy, words.Skip(1).ToArray(), Error, seen);
                    break;
                case "limit":
                    policy = ParseLimits(policy, words.Skip(1).ToArray(), Error, seen);
                    break;
                default:
                    Error($"unknown setting '{setting}': game, api, allow, signatures, trust, run (server, client, " +
                        "fallback) or limit (archive, unpacked, files, code, instructions, time, memory, batch).", words[0].Span);
                    break;
            }
        }
        if (policy.Signatures == FrogModSignatureRule.Off && policy.TrustedKeys.Count > 0)
            diagnostics.Add(new FletProviderDiagnostic(LineCode, "'mods trust' lists keys and 'mods signatures off' reads none: remove one of the two.", default));
        return policy;
    }

    private static FrogModPolicy ParseRun(FrogModPolicy policy, FletManifestToken[] words, Action<string, TextSpan?> error,
        HashSet<string> seen)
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
            policy = ApplyRun(policy, parts[0], parts[1], word.Span, error, seen);
        }
        return policy;
    }

    /// <summary>
    /// One runner setting: <paramref name="side"/> is server, client, all (the line form only) or fallback. With
    /// <paramref name="seen"/> (the line form), a side said before is refused here; the block's keys are checked by
    /// the caller.
    /// </summary>
    private static FrogModPolicy ApplyRun(FrogModPolicy policy, string side, string value, TextSpan span,
        Action<string, TextSpan?> error, HashSet<string>? seen)
    {
        string[] sides = side == "all" ? ["server", "client"] : [side];
        if (seen is not null && side is "server" or "client" or "all" or "fallback")
        {
            foreach (string each in sides)
            {
                if (!seen.Add(each))
                {
                    error($"'{each}' is set twice: one setting says it.", span);
                    return policy;
                }
            }
        }
        if (side == "fallback")
        {
            if (value is "vm" or "none")
                return policy with { FallbackToVm = value == "vm" };
            error($"fallback is 'vm' or 'none', not '{value}'.", span);
            return policy;
        }
        FrogModRunner? runner = value switch
        {
            "vm" => FrogModRunner.Vm,
            "wasm" => FrogModRunner.Wasm,
            "native" => FrogModRunner.Native,
            _ => null
        };
        if (runner is null)
        {
            error($"'{value}' is not a runner: vm, wasm or native.", span);
            return policy;
        }
        switch (side)
        {
            case "server":
                return policy with { Server = runner.Value };
            case "client":
                return policy with { Client = runner.Value };
            case "all":
                return policy with { Server = runner.Value, Client = runner.Value };
            default:
                error($"'{side}' is not a side: server, client or all.", span);
                return policy;
        }
    }

    private static FrogModPolicy ParseLimits(FrogModPolicy policy, FletManifestToken[] words, Action<string, TextSpan?> error,
        HashSet<string> seen)
    {
        if (words.Length == 0)
            error("'mods limit archive=64MiB unpacked=256MiB files=4096 code=16MiB instructions=10000000'.", null);
        foreach (FletManifestToken word in words)
        {
            string[] parts = word.Text.Split('=', 2);
            if (IsLimit(parts[0]) && !seen.Add(parts[0]))
            {
                error($"'{parts[0]}' is set twice: one setting says it.", word.Span);
                continue;
            }
            policy = ApplyLimit(policy, parts[0], parts.Length == 2 ? parts[1] : null, "=", word.Span, error);
        }
        return policy;
    }

    private static bool IsLimit(string name) =>
        name is "archive" or "unpacked" or "files" or "code" or "instructions" or "time" or "memory" or "batch";

    /// <summary>
    /// One limit, <paramref name="name"/> and its <paramref name="text"/> (null when the line wrote no '='), quoted in
    /// messages as written: <c>archive=64MiB</c> in a line, <c>archive = 64MiB</c> in the block.
    /// </summary>
    private static FrogModPolicy ApplyLimit(FrogModPolicy policy, string name, string? text, string separator, TextSpan span,
        Action<string, TextSpan?> error)
    {
        string shown = text is null ? name : name + separator + text;
        if (name == "time")
        {
            if (text is not null && ParseDuration(text) is { } duration)
                return policy with { TimeLimit = duration };
            error($"'{shown}' is not time{separator}<duration> (30s, 500ms, 2min).", span);
            return policy;
        }
        long? value = text is null ? null : ParseSize(text);
        if (value is not > 0)
        {
            error($"'{shown}' is not name{separator}size (64MiB, 4096).", span);
            return policy;
        }
        switch (name)
        {
            case "archive":
                return policy with { MaxArchiveBytes = value.Value };
            case "unpacked":
                return policy with { MaxUnpackedBytes = value.Value };
            case "files" when value <= int.MaxValue:
                return policy with { MaxFiles = (int)value.Value };
            case "files":
                error($"'{shown}': a mod holds at most 2147483647 files.", span);
                return policy;
            case "code":
                return policy with { MaxCodeBytes = value.Value };
            case "instructions":
                return policy with { InstructionBudget = value.Value };
            case "memory" when value >= 16L << 20:
                return policy with { MaxMemoryBytes = value.Value };
            case "memory":
                error($"'{shown}': a mod's process needs at least 16MiB.", span);
                return policy;
            case "batch" when value <= 65536:
                return policy with { HostCallBatch = (int)value.Value };
            case "batch":
                error($"'{shown}': a batch holds at most 65536 calls.", span);
                return policy;
            default:
                error($"unknown limit '{name}': archive, unpacked, files, code, instructions, time, memory or batch.", span);
                return policy;
        }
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

/// <summary>
/// Lets a game's manifest carry its <c>mods</c> block (<c>project.pad</c>) or lines (<c>froglet.fletproj</c>):
/// register it with the host builder.
/// </summary>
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
