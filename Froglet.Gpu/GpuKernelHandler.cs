using Froglet.Extensions;
using Froglet.Gpu.Kernel;
using Froglet.Hosting;
using Froglet.Syntax;

namespace Froglet.Gpu;

/// <summary>
/// Le gestionnaire de `@gpu` : vérifie que la fonction tient dans le sous-ensemble GPU (diagnostics FLET1920 à 1931,
/// à la construction refusée), puis réécrit son corps en
/// <code>if (frogGpuRun("mode=…", "&lt;source&gt;", a, b, …)) { return; }   // puis le corps d'origine</code>
/// Le corps d'origine reste : la VM l'exécute quand `FROG_GPU_MODE=vm` (la référence séquentielle des tests). Une
/// fonction qui reçoit un `GpuArray` n'a pas de corps VM (un GpuArray ne s'indexe pas hors d'un noyau).
/// </summary>
internal sealed class GpuKernelHandler : IFletFunctionLoweringHandler
{
    public const string HandlerId = "frog.gpu.kernel";

    public string Id => HandlerId;

    public Version Version { get; } = new(1, 0);

    public FletFeaturePermission RequiredPermission => FletFeaturePermission.Compiler;

    public IReadOnlyList<StatementSyntax> GenerateMembers(FletLoweringHandlerContext context)
    {
        context.ReportDiagnostic("FLET1713", "@gpu se place au-dessus d'une fonction.");
        return [];
    }

    public BlockStatementSyntax? RewriteFunction(FletFunctionLoweringContext context)
    {
        FunctionDeclarationSyntax function = context.Function;
        string mode = context.AnnotationArguments.TryGetValue("mode", out object? m) && m is string s ? s : "auto";
        long minItems = context.AnnotationArguments.TryGetValue("minItems", out object? n) && n is long l ? l : 65536;
        long workgroup = context.AnnotationArguments.TryGetValue("workgroup", out object? w) && w is long g ? g : 64;
        bool ok = true;
        if (mode is not ("auto" or "gpu" or "cpu" or "required"))
        {
            context.ReportDiagnostic("FLET1931",
                $"@gpu(mode: \"{mode}\") : le mode est \"auto\", \"gpu\", \"cpu\" ou \"required\".", context.OriginSpan);
            ok = false;
        }
        if (minItems < 0)
        {
            context.ReportDiagnostic("FLET1931", "@gpu(minItems) n'est pas négatif.", context.OriginSpan);
            ok = false;
        }
        if (workgroup is < 1 or > 1024 || (workgroup & (workgroup - 1)) != 0)
        {
            context.ReportDiagnostic("FLET1931",
                "@gpu(workgroup) est une puissance de deux entre 1 et 1024 (64 par défaut).", context.OriginSpan);
            ok = false;
        }

        KernelIr? ir = KernelTranslator.Translate(function, out IReadOnlyList<KernelDiagnostic> diagnostics);
        foreach (KernelDiagnostic d in diagnostics)
            context.ReportDiagnostic(d.Code, d.Message, d.Span);
        if (ir is null || !ok)
            return null;

        // Les nœuds produits sont ancrés à l'accolade ouvrante du corps (pas à l'annotation, qui précède `fun`) : le
        // corps réécrit reste après la signature.
        FletSyntaxFactory f = new(function.Body!.OpenBraceToken.Span.Start);
        List<ExpressionSyntax> arguments =
        [
            f.StringLiteral(KernelOptions.Format(mode, minItems, workgroup)),
            f.StringLiteral(context.FunctionSource),
            .. function.Parameters.Select(p => (ExpressionSyntax)f.Name(p.Identifier.Text))
        ];
        CallExpressionSyntax call = f.Call(f.Name(GpuFletModule.RunFunction), [.. arguments]);
        if (ir.Parameters.Any(p => p.Type.IsGpuArray))
            return f.Block(f.Statement(call));
        return f.Block([f.If(call, f.Block(f.Return(null))), .. function.Body!.Statements]);
    }
}
