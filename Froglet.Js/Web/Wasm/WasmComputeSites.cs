using Froglet.Bytecode;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Js.Web.Wasm;

/// <summary>One <c>@compute</c> function: its bytecode id, its name and where the annotation is.</summary>
internal sealed record WasmComputeSite(int FunctionId, string Name, int SourceIndex, TextSpan AnnotationSpan);

/// <summary>
/// Finds the functions marked <c>@compute</c> in every source of a module (the entry file and the files it includes):
/// the bytecode keeps no trace of an annotation, so each source is parsed again and each marked declaration matched
/// with the bytecode function whose entry lies in its body.
/// </summary>
internal static class WasmComputeSites
{
    public const string Annotation = "compute";

    public static IReadOnlyList<WasmComputeSite> Find(
        BytecodeModule module, Action<string, string, int, TextSpan> report)
    {
        List<WasmComputeSite> sites = [];
        for (int source = 0; source < module.Sources.Count; source++)
        {
            SourceText text = module.Sources[source];
            // Cheap filter: most sources have no @compute nor compute fun at all.
            if (!text.ToString().Contains(Annotation, StringComparison.Ordinal))
                continue;
            SyntaxTree tree = SyntaxTree.Parse(text);
            Collect(module, tree.Root.Statements, source, sites, report);
        }
        return sites;
    }

    private static void Collect(BytecodeModule module, IReadOnlyList<StatementSyntax> statements, int source,
        List<WasmComputeSite> sites, Action<string, string, int, TextSpan> report)
    {
        for (int index = 0; index < statements.Count; index++)
        {
            if (statements[index] is not AnnotationStatementSyntax { QualifiedName: Annotation } annotation)
                continue;
            int target = index + 1;
            while (target < statements.Count && statements[target] is AnnotationStatementSyntax)
                target++;
            StatementSyntax? declaration = target < statements.Count ? statements[target] : null;
            if (declaration is ExportDeclarationSyntax export)
                declaration = export.Declaration;
            if (annotation.Arguments.Count > 0 || annotation.OpenParenthesisToken is not null)
            {
                report("FLETJS021", "@compute takes no argument.", source, annotation.Span);
                continue;
            }
            if (declaration is not FunctionDeclarationSyntax function)
            {
                report("FLETJS021", "@compute goes above a top-level function: 'fun name(...): Type { ... }'.", source,
                    annotation.Span);
                continue;
            }
            if (function.IsAsync || function.IsExtern || function.TypeParameters is not null)
            {
                string what = function.IsAsync ? "async" : function.IsExtern ? "extern" : "generic";
                report("FLETJS021", $"@compute function '{function.Identifier.Text}' cannot be {what}: " +
                    "a compute function is a plain function of numbers.", source, annotation.Span);
                continue;
            }
            int id = Match(module, function, source);
            if (id < 0)
                continue; // Never called from what the build emits: nothing to compile.
            sites.Add(new WasmComputeSite(id, function.Identifier.Text, source, annotation.Span));
        }
    }

    /// <summary>The bytecode function compiled from <paramref name="function"/>, or -1.</summary>
    private static int Match(BytecodeModule module, FunctionDeclarationSyntax function, int source)
    {
        TextSpan span = function.Span;
        string name = function.Identifier.Text;
        int best = -1;
        for (int id = 0; id < module.Functions.Count; id++)
        {
            FletFunction candidate = module.Functions[id];
            if (candidate.EntryPoint < 0 || candidate.EntryPoint >= module.Instructions.Count)
                continue;
            Instruction entry = module.Instructions[candidate.EntryPoint];
            if (entry.SourceIndex != source || entry.Span.Start < span.Start || entry.Span.Start > span.End)
                continue;
            string bare = candidate.Name.Split('(')[0];
            int dot = bare.LastIndexOf('.');
            if (dot >= 0)
                bare = bare[(dot + 1)..];
            if (bare != name || candidate.ParameterCount != function.Parameters.Count)
                continue;
            if (best < 0 || candidate.EntryPoint < module.Functions[best].EntryPoint)
                best = id;
        }
        return best;
    }
}
