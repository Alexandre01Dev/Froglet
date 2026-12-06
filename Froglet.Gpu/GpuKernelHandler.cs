using Froglet.Extensions;
using Froglet.Gpu.Kernel;
using Froglet.Hosting;
using Froglet.Syntax;

namespace Froglet.Gpu;

/// <summary>
/// The `@gpu` handler: checks that the function fits in the GPU subset (diagnostics FLET1940 to 1951, at the
/// rejected construct), then rewrites its body as
/// <code>if (frogGpuRun("mode=…", "&lt;source&gt;", a, b, …)) { return; }   // then the original body</code>
/// The original body stays: the VM runs it when `FROG_GPU_MODE=vm` (the sequential reference of the tests). A
/// function that receives a `GpuArray` has no VM body (a GpuArray cannot be indexed outside a kernel).
/// </summary>
internal sealed class GpuKernelHandler : IFletFunctionLoweringHandler
{
    public const string HandlerId = "frog.gpu.kernel";

    public string Id => HandlerId;

    public Version Version { get; } = new(1, 0);

    public FletFeaturePermission RequiredPermission => FletFeaturePermission.Compiler;

    public IReadOnlyList<StatementSyntax> GenerateMembers(FletLoweringHandlerContext context)
    {
        context.ReportDiagnostic("FLET1713", "@gpu goes above a function.");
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
            context.ReportDiagnostic("FLET1951",
                $"@gpu(mode: \"{mode}\"): the mode must be \"auto\", \"gpu\", \"cpu\" or \"required\".", context.OriginSpan);
            ok = false;
        }
        if (minItems < 0)
        {
            context.ReportDiagnostic("FLET1951", "@gpu(minItems) cannot be negative.", context.OriginSpan);
            ok = false;
        }
        if (workgroup is < 1 or > 1024 || (workgroup & (workgroup - 1)) != 0)
        {
            context.ReportDiagnostic("FLET1951",
                "@gpu(workgroup) must be a power of two between 1 and 1024 (64 by default).", context.OriginSpan);
            ok = false;
        }

        KernelIr? ir = KernelTranslator.Translate(function, out IReadOnlyList<KernelDiagnostic> diagnostics);
        foreach (KernelDiagnostic d in diagnostics)
            context.ReportDiagnostic(d.Code, d.Message, d.Span);
        if (ir is null || !ok)
            return null;

        // The generated nodes are anchored at the body's opening brace (not at the annotation, which precedes `fun`):
        // the rewritten body stays after the signature.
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
