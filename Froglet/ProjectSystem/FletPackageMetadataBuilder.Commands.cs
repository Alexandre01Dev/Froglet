using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>
/// The command-line tool settings of a manifest (Docs/MANIFEST.md, Docs/PACKAGES.md "Command-line tools"):
/// <c>commands</c> (FLET1527), <c>sandbox</c> (FLET1528) and the project's own <c>tools</c> (FLET1529). Lowered to
/// the lines <c>command &lt;name&gt; &lt;function&gt; ["description"]</c>, <c>sandbox &lt;key&gt; &lt;value&gt;…</c>
/// and <c>tool &lt;package&gt; &lt;range&gt;</c>.
/// </summary>
internal sealed partial class FletPackageMetadataBuilder
{
    public const string CommandCode = "FLET1527";
    public const string SandboxCode = "FLET1528";
    public const string ToolCode = "FLET1529";

    private readonly List<FletPackageCommand> _commands = [];
    private readonly Dictionary<string, (List<string> Values, TextSpan Span)> _sandbox = new(StringComparer.Ordinal);
    private readonly List<FletProjectDependency> _tools = [];
    private readonly List<TextSpan> _toolSpans = [];
    private readonly List<FletJsonErrorField> _jsonErrors = [];
    private TextSpan? _jsonErrorsSpan;

    /// <summary><c>json-errors pond 1</c>, from <c>json-errors { pond = 1 }</c>.</summary>
    private void ParseJsonError(IReadOnlyList<FletManifestWord> words, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        _jsonErrorsSpan ??= span;
        if (words.Count != 3)
        {
            diagnostics.Report(CommandCode,
                "Expected the envelope of the tool's JSON errors as fields, for example json-errors { pond = 1 }.", source, span);
            return;
        }
        FletManifestWord name = words[1];
        FletManifestWord value = words[2];
        if (FletJsonErrorField.NameRefusal(name.Text) is { } nameRefusal)
        {
            diagnostics.Report(CommandCode, $"Invalid field of json-errors: {nameRefusal}.", source, name.Span);
            return;
        }
        if (_jsonErrors.Any(existing => existing.Name == name.Text))
        {
            diagnostics.Report(CommandCode, $"json-errors already has the field '{name.Text}'.", source, name.Span);
            return;
        }
        if (FletJsonErrorField.ValueRefusal(value.Text, value.Quoted) is { } valueRefusal)
        {
            diagnostics.Report(CommandCode, $"Invalid value of json-errors' '{name.Text}': {valueRefusal}.", source, value.Span);
            return;
        }
        if (_jsonErrors.Count == FletJsonErrorField.MaxFields)
        {
            diagnostics.Report(CommandCode, $"json-errors has at most {FletJsonErrorField.MaxFields} fields.", source, name.Span);
            return;
        }
        _jsonErrors.Add(new FletJsonErrorField(name.Text, value.Text, !value.Quoted));
    }

    /// <summary><c>command fmt check.main "Formats files"</c>.</summary>
    private void ParseCommand(IReadOnlyList<FletManifestWord> words, int line, SourceText source, TextSpan span,
        DiagnosticBag diagnostics)
    {
        if (words.Count is < 3 or > 4)
        {
            diagnostics.Report(CommandCode,
                "Expected a command's name and its function, for example commands { fmt = main } or " +
                "commands { fmt { function = check.main, description = \"Formats files\" } }.", source, span);
            return;
        }
        FletManifestWord name = words[1];
        if (FletCommandNames.Refusal(name.Text) is { } refusal)
        {
            diagnostics.Report(CommandCode, $"Invalid command name: {refusal}", source, name.Span);
            return;
        }
        if (_commands.Any(existing => existing.Name == name.Text))
        {
            diagnostics.Report(CommandCode, $"The command '{name.Text}' is already declared.", source, name.Span);
            return;
        }
        FletManifestWord function = words[2];
        if (!FletCommandNames.IsFunctionReference(function.Text))
        {
            diagnostics.Report(CommandCode,
                $"'{function.Text}' is not a function: write its name (main), or its module and name (check.main).",
                source, function.Span);
            return;
        }
        string? description = words.Count == 4 ? words[3].Text : null;
        if (description is not null && (description.Length > 200 || description.Any(char.IsControl)))
        {
            diagnostics.Report(CommandCode, "A command's description is one line of at most 200 characters.", source,
                words[3].Span);
            return;
        }
        _commands.Add(new FletPackageCommand(name.Text, function.Text, description, line));
    }

    /// <summary><c>sandbox fs cwd</c>, <c>sandbox env NO_COLOR "FROG_*"</c>.</summary>
    private void ParseSandbox(IReadOnlyList<FletManifestWord> words, SourceText source, TextSpan span, DiagnosticBag diagnostics)
    {
        FletManifestWord key = words[1];
        if (!FletCommandSandbox.Keys.Contains(key.Text, StringComparer.Ordinal))
        {
            diagnostics.Report(SandboxCode,
                $"Unknown sandbox key '{key.Text}': expected {string.Join(", ", FletCommandSandbox.Keys)}.", source, key.Span);
            return;
        }
        if (_sandbox.ContainsKey(key.Text))
        {
            diagnostics.Report(SandboxCode, $"The sandbox already says '{key.Text}'.", source, key.Span);
            return;
        }
        if (words.Count < 3)
        {
            diagnostics.Report(SandboxCode,
                $"'{key.Text}' needs at least one value; leave the key out to give the commands nothing.", source, span);
            return;
        }
        List<string> values = [];
        foreach (FletManifestWord value in words.Skip(2))
        {
            if (FletCommandSandbox.Refusal(key.Text, value.Text) is { } refusal)
            {
                diagnostics.Report(SandboxCode, refusal, source, value.Span);
                return;
            }
            if (!values.Contains(value.Text, StringComparer.Ordinal))
                values.Add(value.Text);
        }
        _sandbox[key.Text] = (values, span);
    }

    /// <summary><c>tool alice.fmt ^1.4</c>: a tool the project's <c>frog x</c> runs.</summary>
    private void ParseTool(string[] parts, int line, SourceText source, TextSpan span, TextSpan nameSpan, DiagnosticBag diagnostics)
    {
        if (parts.Length < 3)
        {
            diagnostics.Report(ToolCode, "Expected a tool's package and version range, for example tools { alice.fmt = \"^1.4\" }.",
                source, span);
            return;
        }
        string name = parts[1];
        if (!IsValidPackageName(name))
        {
            diagnostics.Report(ToolCode, $"Invalid tool name '{name}': {FletPackageNaming.Refusal(name)}", source, nameSpan);
            return;
        }
        if (_tools.Any(existing => existing.Name == name))
        {
            diagnostics.Report(ToolCode, $"The tool '{name}' is already declared.", source, nameSpan);
            return;
        }
        string rangeText = string.Join(' ', parts.Skip(2));
        if (FletGitSource.LooksLikeGit(rangeText))
        {
            diagnostics.Report(ToolCode, $"A tool comes from a registry: give '{name}' a version range.", source, span);
            return;
        }
        if (!FletVersionRange.TryParse(rangeText, out FletVersionRange? range, out string? error))
        {
            diagnostics.Report(ToolCode, $"Invalid version range for '{name}': {error}", source, span);
            return;
        }
        _tools.Add(new FletProjectDependency(name, range!, line));
        _toolSpans.Add(nameSpan);
    }

    /// <summary>
    /// The checks that need the whole manifest: a sandbox key the package's <c>capabilities</c> do not declare, a
    /// sandbox without commands, a tool that is also a dependency.
    /// </summary>
    public void FinishCommands(SourceText source, DiagnosticBag diagnostics)
    {
        foreach ((string key, (_, TextSpan span)) in _sandbox.OrderBy(pair => pair.Value.Span.Start))
        {
            string capability = FletCommandSandbox.CapabilityOf(key);
            if (!_capabilities.Contains(capability, StringComparer.Ordinal))
            {
                diagnostics.Report(SandboxCode,
                    $"The sandbox gives the commands '{key}', but the package does not declare it: add " +
                    $"'capabilities {capability}', the ceiling its code is compiled against.", source, span);
            }
        }
        if (_sandbox.Count > 0 && _commands.Count == 0)
        {
            diagnostics.Report(SandboxCode, "'sandbox' says what commands receive, and the package declares no commands.",
                source, _sandbox.Values.MinBy(entry => entry.Span.Start).Span);
        }
        if (_jsonErrorsSpan is { } jsonErrors && _commands.Count == 0)
            diagnostics.Report(CommandCode, "'json-errors' shapes the refusals of commands, and the package declares no commands.", source, jsonErrors);
        for (int index = 0; index < _tools.Count; index++)
        {
            if (_dependencies.Any(dependency => dependency.Name == _tools[index].Name))
            {
                diagnostics.Report(ToolCode,
                    $"'{_tools[index].Name}' is already a dependency: 'frog x' runs its commands at the locked version.",
                    source, _toolSpans[index]);
            }
        }
    }

    private static IReadOnlyList<FletManifestWord> Plain(string[] parts, TextSpan span) =>
        parts.Select(part => new FletManifestWord(part, span, false)).ToArray();

    private FletCommandSandbox BuildSandbox() => _sandbox.Count == 0
        ? FletCommandSandbox.Empty
        : new FletCommandSandbox(Values("net"), Values("fs"), Values("fs-read"), Values("env"));

    private IReadOnlyList<string> Values(string key) =>
        _sandbox.TryGetValue(key, out (List<string> Values, TextSpan Span) entry) ? entry.Values.ToArray() : [];
}
