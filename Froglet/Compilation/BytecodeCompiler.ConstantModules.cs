using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

// Constant modules included with `include "file.ext" as alias` (LilyFrame A10). Member access on the alias
// resolves statically; each use materialises the value with ordinary constant, list, and map instructions.
internal sealed partial class BytecodeCompiler
{
    private enum ConstantPathKind : byte
    {
        NotConstant,
        Resolved,
        MissingMember
    }

    private readonly record struct ConstantPath(
        ConstantPathKind Kind,
        FletConstantExport? Export,
        string DisplayPath,
        SyntaxToken? MissingToken,
        IReadOnlyList<string> Candidates);

    private ConstantPath ResolveConstantPath(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case NameExpressionSyntax name:
            {
                string alias = name.IdentifierToken.Text;
                // A source module's alias is no value by itself: its constants are reached as its members.
                if (!_currentModule.Source.ConstantModules.TryGetValue(alias, out ConstantModuleBinding? binding) ||
                    binding.IsSourceModuleAlias || TryLookupVariable(alias, out _))
                {
                    return new ConstantPath(ConstantPathKind.NotConstant, null, alias, null, []);
                }
                return new ConstantPath(ConstantPathKind.Resolved, binding.Root, alias, null, []);
            }
            // `alias.NAME` of a source module's exported constant; any other member is the module's own (a function).
            case MemberAccessExpressionSyntax
            {
                IsSafe: false, Receiver: NameExpressionSyntax { IdentifierToken.Text: var sourceAlias }
            } sourceMember
                when _currentModule.Source.ConstantModules.TryGetValue(sourceAlias, out ConstantModuleBinding? source) &&
                     source.IsSourceModuleAlias && !TryLookupVariable(sourceAlias, out _):
            {
                string memberName = sourceMember.NameToken.Text;
                FletConstantExport? constant = source.Module.Exports.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, memberName, StringComparison.Ordinal));
                return constant is null
                    ? new ConstantPath(ConstantPathKind.NotConstant, null, sourceAlias + "." + memberName, null, [])
                    : new ConstantPath(ConstantPathKind.Resolved, constant, sourceAlias + "." + memberName, null, []);
            }
            case MemberAccessExpressionSyntax { IsSafe: false } memberAccess:
            {
                ConstantPath receiver = ResolveConstantPath(memberAccess.Receiver);
                if (receiver.Kind != ConstantPathKind.Resolved)
                    return receiver;

                string memberName = memberAccess.NameToken.Text;
                string displayPath = $"{receiver.DisplayPath}.{memberName}";
                if (receiver.Export!.Members.Count == 0 && receiver.Export.Value.Kind != FletValueKind.Map)
                {
                    // A list, string, or number: its members are the ordinary native ones.
                    return new ConstantPath(ConstantPathKind.NotConstant, null, displayPath, null, []);
                }
                IReadOnlyList<FletConstantExport> children = GetConstantChildren(receiver.Export);
                FletConstantExport? child = children.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, memberName, StringComparison.Ordinal));
                return child is null
                    ? new ConstantPath(
                        ConstantPathKind.MissingMember,
                        receiver.Export,
                        receiver.DisplayPath,
                        memberAccess.NameToken,
                        children.Select(candidate => candidate.Name).ToArray())
                    : new ConstantPath(ConstantPathKind.Resolved, child, displayPath, null, []);
            }
            default:
                return new ConstantPath(ConstantPathKind.NotConstant, null, string.Empty, null, []);
        }
    }

    private static IReadOnlyList<FletConstantExport> GetConstantChildren(FletConstantExport export)
    {
        if (export.Members.Count > 0)
            return export.Members;
        if (export.Value.Kind != FletValueKind.Map)
            return Array.Empty<FletConstantExport>();

        // A plain map value is navigable too: `s.card.padding` reads entry "padding" of the map `card`.
        return export.Value.Entries
            .Select(entry => new FletConstantExport(entry.Key, entry.Value, null, export.Span))
            .ToArray();
    }

    private bool TryCompileConstantName(NameExpressionSyntax name)
    {
        ConstantPath path = ResolveConstantPath(name);
        if (path.Kind != ConstantPathKind.Resolved)
            return false;

        EmitConstantValue(path.Export!.Value, name.Span);
        return true;
    }

    private bool TryCompileConstantMemberAccess(MemberAccessExpressionSyntax memberAccess)
    {
        ConstantPath path = ResolveConstantPath(memberAccess);
        switch (path.Kind)
        {
            case ConstantPathKind.Resolved:
                EmitConstantValue(path.Export!.Value, memberAccess.Span);
                return true;
            case ConstantPathKind.MissingMember:
                ReportMissingConstantMember(path);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), memberAccess.Span);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Whether a member access names a constant module member, or a member such a module lacks.</summary>
    private bool IsConstantModuleMember(MemberAccessExpressionSyntax memberAccess) =>
        ResolveConstantPath(memberAccess).Kind != ConstantPathKind.NotConstant;

    /// <summary>Rejects calling or assigning a constant module member; true when the target was one.</summary>
    private bool ReportConstantMemberMisuse(MemberAccessExpressionSyntax target, string action)
    {
        ConstantPath path = ResolveConstantPath(target);
        if (path.Kind == ConstantPathKind.NotConstant)
            return false;
        if (path.Kind == ConstantPathKind.MissingMember)
        {
            ReportMissingConstantMember(path);
            return true;
        }

        Report(
            "FLET1285",
            $"'{path.DisplayPath}' is a constant module value and cannot be {action}.",
            target.Span);
        return true;
    }

    private bool TryInferConstantType(ExpressionSyntax expression, out string typeName)
    {
        ConstantPath path = expression is NameExpressionSyntax or MemberAccessExpressionSyntax
            ? ResolveConstantPath(expression)
            : default;
        if (path.Kind == ConstantPathKind.NotConstant)
        {
            typeName = string.Empty;
            return false;
        }

        typeName = path.Kind == ConstantPathKind.Resolved
            ? VisibleConstantType(path.Export!.TypeName)
            : FletTypeFacts.Any;
        return true;
    }

    /// <summary>A declared provider type is used when Froglet knows it; otherwise the value is gradual (Any).</summary>
    private string VisibleConstantType(string typeName) =>
        _host.IsKnownType(typeName) || TryResolveClass(FletTypeFacts.GetNonNullableTypeName(typeName), out _)
            ? typeName
            : FletTypeFacts.Any;

    private void ReportMissingConstantMember(ConstantPath path)
    {
        string memberName = path.MissingToken!.Text;
        string? suggestion = SuggestName(memberName, path.Candidates);
        string help = suggestion is not null
            ? $" Did you mean '{suggestion}'?"
            : path.Candidates.Count == 0
                ? " It has no members."
                : $" Available members: {string.Join(", ", path.Candidates.Order(StringComparer.Ordinal))}.";
        Report(
            "FLET1284",
            $"'{path.DisplayPath}' has no member '{memberName}'.{help}",
            path.MissingToken.Span);
    }

    private void EmitConstantValue(FletConstantValue value, TextSpan span)
    {
        switch (value.Kind)
        {
            case FletValueKind.List:
                foreach (FletConstantValue item in value.Items)
                    EmitConstantValue(item, span);
                Emit(OpCode.CreateList, value.Items.Count, span);
                break;
            case FletValueKind.Map:
                foreach (KeyValuePair<string, FletConstantValue> entry in value.Entries)
                {
                    Emit(OpCode.LoadConstant, AddConstant(FletValue.FromString(entry.Key)), span);
                    EmitConstantValue(entry.Value, span);
                }
                Emit(OpCode.CreateMap, value.Entries.Count, span);
                break;
            default:
                Emit(OpCode.LoadConstant, AddConstant(value.Scalar), span);
                break;
        }
    }

    /// <summary>The closest candidate within a small edit distance, for "did you mean" help.</summary>
    internal static string? SuggestName(string name, IEnumerable<string> candidates)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        int threshold = Math.Max(2, name.Length / 3);
        foreach (string candidate in candidates)
        {
            int distance = EditDistance(name.ToLowerInvariant(), candidate.ToLowerInvariant());
            if (distance <= threshold && distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }
        return best;
    }

    private static int EditDistance(string left, string right)
    {
        int[] previous = new int[right.Length + 1];
        int[] current = new int[right.Length + 1];
        for (int column = 0; column <= right.Length; column++)
            previous[column] = column;

        for (int row = 1; row <= left.Length; row++)
        {
            current[0] = row;
            for (int column = 1; column <= right.Length; column++)
            {
                int cost = left[row - 1] == right[column - 1] ? 0 : 1;
                current[column] = Math.Min(
                    Math.Min(current[column - 1] + 1, previous[column] + 1),
                    previous[column - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[right.Length];
    }
}
