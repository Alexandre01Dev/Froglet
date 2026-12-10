using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Js.Web;

// The dev build's additions and the evaluation console's compiler (FletWebEvalSession). Nothing here runs for a
// production build: Emitter.Dev is false unless CompileFile/CompileSource is asked for a dev build.
public static partial class FletWebCompiler
{
    /// <summary>
    /// An expression of the console compiled as the function <paramref name="evalName"/> (its value held in the local
    /// <c>&lt;evalName&gt;_value</c>) appended to
    /// <paramref name="source"/>: its program (to map its names to the running page's) and the JavaScript that calls
    /// it, with this program's ids (f…, g…, R…), or the diagnostics.
    /// </summary>
    internal static DevEvalCompilation CompileEval(string source, string filePath, FletHost host, string evalName,
        int appendedStart)
    {
        FletCompilation compilation = FletCompilation.Create(source, filePath);
        FletCompilationResult compiled = compilation.Compile(host);
        if (!compiled.IsSuccess)
            return new DevEvalCompilation(null, null, -1, null, compiled.Diagnostics, _ => false);
        BytecodeModule module = compiled.Module!;
        int evalId = -1;
        for (int id = 0; id < module.Functions.Count; id++)
        {
            if (module.Functions[id].Name == evalName)
                evalId = id;
        }
        // What the expression itself declares: the function and the anonymous functions written in it.
        bool IsNew(int id)
        {
            if (id == evalId)
                return true;
            FletFunction function = module.Functions[id];
            if (!function.Name.StartsWith("$lambda:", StringComparison.Ordinal) || function.EntryPoint < 0 ||
                function.EntryPoint >= module.Instructions.Count)
                return false;
            Instruction entry = module.Instructions[function.EntryPoint];
            return entry.SourceIndex == 0 && entry.Span.Start >= appendedStart;
        }
        if (evalId < 0)
            return new DevEvalCompilation(module, null, -1, null, compiled.Diagnostics, IsNew);
        Emitter emitter = new(module, host, compilation.SyntaxTree) { Dev = true };
        (string? code, IReadOnlyList<Diagnostic> diagnostics) = emitter.EmitEval(evalId, IsNew);
        // The expression's static type: the type of the local the function holds its value in.
        string? type = module.DebugInfo.GetLocals(evalId)
            .FirstOrDefault(local => local.Name == evalName + "_value")?.TypeName;
        return new DevEvalCompilation(module, code, evalId, type, [.. compiled.Diagnostics, .. diagnostics], IsNew);
    }

    internal sealed record DevEvalCompilation(BytecodeModule? Module, string? JavaScript, int EvalId, string? ReturnTypeName,
        IReadOnlyList<Diagnostic> Diagnostics, Func<int, bool> IsNew);

    private sealed partial class Emitter
    {
        /// <summary>Every function with code: what a dev build tries to keep.</summary>
        private IEnumerable<int> DevFunctionIds() =>
            Enumerable.Range(0, module.Functions.Count).Where(id =>
                module.Functions[id].EntryPoint >= 0 && module.Functions[id].EntryPoint < module.Instructions.Count);

        /// <summary>A function only the dev build keeps: left out, without a diagnostic, when the web build cannot take it.</summary>
        private static string? EmitDevBody(JsModuleContext context, TypedFunction function)
        {
            try
            {
                return new JsFunctionEmitter(context, function, function.Function.EntryPoint, function.EndPoint, topLevel: false)
                    .EmitBody();
            }
            catch (JsUnsupportedException)
            {
                return null;
            }
        }

        /// <summary>Every record and enum defined, for the values an expression in the console makes.</summary>
        private void AddDevDefinitions(JsModuleContext context)
        {
            for (int id = 0; id < module.Records.Count; id++)
                context.Record(id);
            for (int id = 0; id < module.Enums.Count; id++)
                context.Enum(id);
        }

        /// <summary>A definition's field names, for the console's preview of its values: <c>,fn:["x","y"]</c>.</summary>
        private static string DevFieldNames(IEnumerable<string> names) =>
            ",fn:[" + string.Join(',', names.Select(JsText.Quote)) + "]";

        /// <summary>The console's agent (froglet-dev.js), and a std.dom page's messages on its channel handed to it.</summary>
        private static string DevAgent(bool usesDom)
        {
            StringBuilder output = new();
            foreach (string line in JsRuntimeLibrary.Resource("Froglet.Js.Web.froglet-dev.js").Split('\n'))
            {
                if (line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal))
                    output.Append(line).Append('\n');
            }
            if (usesDom)
                output.Append("{const m=$fl.message;$fl.message=(c,p)=>c===\"froglet.eval\"?($dv(p),null):m(c,p)}\n");
            return output.ToString();
        }

        /// <summary>
        /// The code the console's agent evaluates: the functions the expression declares (<paramref name="isNew"/>), the
        /// type tests and cells they use, then the call of <paramref name="evalId"/>, whose value the eval returns.
        /// </summary>
        public (string? Code, IReadOnlyList<Diagnostic> Diagnostics) EmitEval(int evalId, Func<int, bool> isNew)
        {
            FletLoweredModule lowered = FletLoweredModule.Create(module);
            FletFunction initializer = new("$module", 0, Array.Empty<FletParameterInfo>(), 0, FletTypeFacts.Void);
            TypedBytecodeLowerer initializerLowerer = new(lowered, host, typedMaps: true, typedCells: true);
            if (!initializerLowerer.TryLower(initializer, out TypedFunction? typedInitializer, out FletIlFallbackReason? failure))
            {
                Report("FLETJS010", $"The module's top-level code could not be typed for the web build: {failure}", 0, 0);
                return (null, _diagnostics);
            }
            TypedBytecodeLowerer functionLowerer = new(lowered, host,
                FletCCompiler.GlobalTypesForFunctions(module, typedInitializer!.GlobalTypes, lowered.GetExtentEnd(0)),
                typedMaps: true, typedCells: true);
            Dictionary<int, TypedFunction> typed = [];
            foreach (int id in lowered.CollectReachableFunctionIds(evalId).Order())
            {
                if (!functionLowerer.TryLower(module.Functions[id], out TypedFunction? function, out FletIlFallbackReason? reason))
                {
                    if (!isNew(id))
                        continue;
                    Instruction at = module.Instructions[module.Functions[id].EntryPoint];
                    Report("FLETJS010", $"The expression could not be typed for the web build: {reason}",
                        at.SourceIndex, at.Span.Start, at.Span.Length);
                    return (null, _diagnostics);
                }
                typed.Add(id, function!);
            }

            JsModuleContext context = new(module, host, typed);
            StringBuilder functions = new();
            foreach ((int id, TypedFunction function) in typed.Where(entry => isNew(entry.Key)).OrderBy(entry => entry.Key))
            {
                string? body = EmitBody(context, function, function.Function.EntryPoint, function.EndPoint, topLevel: false);
                if (body is null)
                    return (null, _diagnostics);
                List<string> parameterNames = [];
                for (int capture = 0; capture < function.Function.Captures.Count; capture++)
                    parameterNames.Add("u" + capture.ToString(CultureInfo.InvariantCulture));
                for (int parameter = 0; parameter < function.Function.ParameterCount; parameter++)
                    parameterNames.Add("l" + parameter.ToString(CultureInfo.InvariantCulture));
                functions.Append("function ").Append(JsFunctionEmitter.FunctionName(id)).Append('(')
                    .Append(string.Join(',', parameterNames)).Append("){\n").Append(body).Append("}\n");
            }
            string call = JsFunctionEmitter.FunctionName(evalId) + "()";
            if (IsRawFloat(typed[evalId].ReturnType))
                call = context.Use("fb") + "(" + call + ")";
            string code = context.PredicateDefinitions + context.CellDeclarations() + functions + call + ";\n";
            return (code, _diagnostics);
        }
    }
}
