using Froglet.Diagnostics;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Extensions;

internal sealed partial class FletModulePolicy
{
    // Keyed by the first token of the selected module path, in the rewritten source.
    private readonly Dictionary<(string File, int Position), string> _contracts = new();

    public string? Contract(SourceText source, int position) => _contracts.GetValueOrDefault((source.FilePath, position));

    private static string ModuleName(SyntaxToken[] tokens, ref int index)
    {
        if (index >= tokens.Length || tokens[index].Kind != SyntaxKind.IdentifierToken)
            return "";
        int start = index++;
        while (index + 1 < tokens.Length && tokens[index].Text == "." && tokens[index + 1].Kind == SyntaxKind.IdentifierToken)
            index += 2;
        return string.Concat(tokens[start..index].Select(t => t.Text));
    }

    private void ApplyScopes(SourceText source, DiagnosticBag errors, List<Edit> edits, SyntaxToken[] tokens,
        int first, Dictionary<string, string> file, Dictionary<string, FletSyntaxSetting> denied, bool forEditor,
        List<FletSyntaxSetting> settings)
    {
        var disabled = new Stack<(int Depth, int Start, string Name)>();
        var scopes = new Stack<(int Depth, string Role, string Provider)>();
        Dictionary<(string Role, string Provider), string> aliases = [];
        FletFreshNames? names = null;
        int depth = 0;
        for (int i = first; i < tokens.Length - 1; i++)
        {
            SyntaxToken token = tokens[i];
            if (token.Text == "{")
                depth++;
            if (token.Text == "}")
            {
                if (scopes.TryPeek(out var scope) && scope.Depth == depth)
                    scopes.Pop();
                if (disabled.TryPeek(out var local) && local.Depth == depth)
                {
                    disabled.Pop();
                    AddRestriction(source, local.Name, local.Start, token.Position);
                }
                depth--;
            }

            if (token.Text == "with" && i + 2 < tokens.Length && tokens[i + 1].Text == "disable" &&
                tokens[i + 2].Text == "(")
            {
                int end = i + 3;
                while (end < tokens.Length && tokens[end].Text is not (")" or "{" or ";" or "}"))
                    end++;
                string name = string.Concat(tokens[(i + 3)..end].Select(t => t.Text));
                if (end + 1 >= tokens.Length || tokens[end].Text != ")" || tokens[end + 1].Text != "{" ||
                    !FletSyntaxSettings.IsValidName(name))
                {
                    errors.Report("FLET1763", "Write with disable(keyword) { ... }.", source, token.Span);
                    return;
                }
                disabled.Push((depth + 1, tokens[end + 1].Span.End, name));
                edits.Add(new(TextSpan.FromBounds(token.Position, tokens[end].Span.End), ""));
                i = end;
                continue;
            }

            // Leave all other 'with' forms (including 'with syntax') to their normal parsers.
            if (token.Text == "with" && i + 5 < tokens.Length &&
                tokens[i + 1].Kind == SyntaxKind.IdentifierToken && tokens[i + 2].Text == "(")
            {
                int end = i + 3;
                string provider = ModuleName(tokens, ref end);
                if (end + 1 < tokens.Length && tokens[end].Text == ")" && tokens[end + 1].Text == "{" &&
                    FletPackageNames.IsModuleName(provider))
                {
                    string role = tokens[i + 1].Text;
                    scopes.Push((depth + 1, role, provider));
                    edits.Add(new(TextSpan.FromBounds(token.Position, tokens[end].Span.End), ""));
                    i = end;
                    continue;
                }
            }

            if (depth == 0 && token.Text is "import" or "include")
            {
                int path = i + 1;
                int end = path;
                string module = ModuleName(tokens, ref end);
                if (module.Length == 0)
                    continue;
                int pathEnd = end;
                if (token.Text == "import")
                {
                    if (end + 1 < tokens.Length && tokens[end].Text == "." && tokens[end + 1].Text is "{" or "*")
                    {
                        end += 2;
                        if (tokens[end - 1].Text == "{")
                        {
                            while (end < tokens.Length && tokens[end].Text != "}")
                                end++;
                            end++;
                        }
                    }
                    else if (module.LastIndexOf('.') is int dot && dot > 0)
                    {
                        module = module[..dot];
                        pathEnd -= 2;
                    }
                    else
                        continue;
                }
                string? provider = Default(module);
                if (token.Text == "import" && end < tokens.Length && tokens[end].Text == "from")
                {
                    int from = end++;
                    provider = ModuleName(tokens, ref end);
                    if (!FletPackageNames.IsModuleName(provider))
                    {
                        errors.Report("FLET1763", "Expected a provider module after 'from'.", source, tokens[from].Span);
                        return;
                    }
                    edits.Add(new(TextSpan.FromBounds(tokens[from].Position, tokens[end - 1].Span.End), ""));
                }
                if (end + 1 < tokens.Length && tokens[end].Text == "as")
                    end += 2;
                if (end + 1 < tokens.Length && tokens[end].Text == "without" && tokens[end + 1].Text == "syntax")
                {
                    var span = TextSpan.FromBounds(tokens[end].Position, tokens[end + 1].Span.End);
                    var restriction = new FletSyntaxSetting(provider ?? module, true, source.GetPosition(span.Start).Line,
                        source.GetText(span), span) { FileName = Path.GetFileName(source.FilePath) };
                    settings.Add(restriction);
                    edits.Add(new(span, ""));
                    end += 2;
                }
                if (!forEditor && provider is not null && provider != module && Allowed(module, provider, token))
                    edits.Add(new(TextSpan.FromBounds(tokens[path].Position, tokens[pathEnd - 1].Span.End), provider, module));
                i = end - 1;
                continue;
            }

            if (forEditor || tokens[i + 1].Text != "." || i > 0 && tokens[i - 1].Text == ".")
                continue;
            string key = token.Text;
            string? selected = scopes.FirstOrDefault(s => s.Role == key).Provider ?? Default(key);
            if (selected is null || !Allowed(key, selected, token))
                continue;
            if (!aliases.TryGetValue((key, selected), out string? alias))
            {
                names ??= new(source);
                alias = names.Local(token, key);
                aliases.Add((key, selected), alias);
                // Includes are module declarations. Their position has no effect on initialization.
                TextSpan at = new(source.Length, 0);
                edits.Add(new(at, "\ninclude "));
                edits.Add(new(at, selected, key));
                edits.Add(new(at, $" as {alias};\n"));
            }
            edits.Add(new(token.Span, alias));
        }

        foreach (var local in disabled)
            AddRestriction(source, local.Name, local.Start, source.Length);

        string? Default(string role) => file.GetValueOrDefault(role) ?? _options.Replacements.GetValueOrDefault(role);

        bool Allowed(string role, string provider, SyntaxToken token)
        {
            if (!denied.TryGetValue(role, out var deny) && !denied.TryGetValue(provider, out deny))
                return true;
            errors.Report("FLET1760", $"Cannot select '{provider}' for '{role}' because of {deny.Origin}.", source, token.Span);
            return false;
        }
    }
}
