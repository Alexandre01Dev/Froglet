using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Lexing;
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

        /// <summary>
        /// The console's agent (froglet-dev.js) after the tables hot reload reads (<see cref="DevReloadTables"/>), and a
        /// std.dom page's messages on its channel handed to it: to the module that replaced this one, after a reload.
        /// </summary>
        private string DevAgent(JsModuleContext context, bool usesDom)
        {
            StringBuilder output = new(DevReloadTables(context));
            foreach (string line in JsRuntimeLibrary.Resource("Froglet.Js.Web.froglet-dev.js").Split('\n'))
            {
                if (line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal))
                    output.Append(line).Append('\n');
            }
            if (usesDom)
                output.Append("{const m=$fl.message;$fl.message=(c,p)=>$dn?$dn.message(c,p):c===\"froglet.eval\"?($dv(p),null):m(c,p)}\n");
            return output.ToString();
        }

        /// <summary>
        /// What hot reload carries from a module to the next (froglet-dev.js): <c>$dst</c>, each store field as
        /// <c>[name, type, getter, setter]</c> (the name is the field's, or <c>store.field</c> when the app has more than
        /// one store), and <c>$ddef</c>, each record (<c>r</c>), enum (<c>n</c>) and class (<c>o</c>) by name as
        /// <c>[definition, shape]</c>, the shape being the names and types of its fields or variants.
        /// </summary>
        private string DevReloadTables(JsModuleContext context)
        {
            // A store field is the variable __st_<name> beside its signal __st_<name>__s, in one file (Lexer.Markup's LexStore).
            List<(string File, string Name, int Slot)> fields = [];
            HashSet<string> variables = [];
            for (int slot = 0; slot < module.GlobalNames.Count; slot++)
                variables.Add(DevGlobalFile(slot) + "\u0001" + DevPlainName(module.GlobalNames[slot]));
            for (int slot = 0; slot < module.GlobalNames.Count; slot++)
            {
                string name = DevPlainName(module.GlobalNames[slot]);
                string file = DevGlobalFile(slot);
                if (name.StartsWith(StoreFieldPrefix, StringComparison.Ordinal) && name.Length > StoreFieldPrefix.Length &&
                    variables.Contains(file + "\u0001" + name + FletStateMarkers.IdSuffix))
                {
                    fields.Add((file, name[StoreFieldPrefix.Length..], slot));
                }
            }
            bool qualified = fields.Select(field => field.File).Distinct(StringComparer.Ordinal).Count() > 1;
            StringBuilder output = new("const $dst=[");
            foreach ((string file, string name, int slot) in fields)
            {
                string fileName = Path.GetFileName(file);
                int dot = fileName.IndexOf('.');
                string display = qualified ? (dot > 0 ? fileName[..dot] : fileName) + "." + name : name;
                string type = module.DebugInfo.GetGlobalTypeName(slot) is { } typeName ? DevType(typeName) : "Any";
                string variable = "g" + slot.ToString(CultureInfo.InvariantCulture);
                output.Append('[').Append(JsText.Quote(display)).Append(',').Append(JsText.Quote(type))
                    .Append(",()=>").Append(variable).Append(",v=>{").Append(variable).Append("=v}],");
            }
            output.Append("];\nconst $ddef={r:{");
            foreach (int id in context.Records)
            {
                FletRecordDefinition record = module.Records[id];
                DevDefinition(output, record.Name, "R" + id.ToString(CultureInfo.InvariantCulture),
                    record.Fields.Select(field => field.Name + ":" + DevType(field.TypeName)));
            }
            output.Append("},n:{");
            foreach (int id in context.Enums)
            {
                FletEnumDefinition enumeration = module.Enums[id];
                DevDefinition(output, enumeration.Name, "N" + id.ToString(CultureInfo.InvariantCulture),
                    enumeration.Variants.Select(variant => variant.Name + "(" + string.Join(',', variant.PayloadTypes.Select(DevType)) + ")"));
            }
            output.Append("},o:{");
            foreach (int id in context.Classes)
            {
                FletClass definition = module.Classes[id];
                DevDefinition(output, definition.Name, "O" + id.ToString(CultureInfo.InvariantCulture),
                    definition.Fields.Select(field => field.Name + ":" + (field.TypeName is null ? "Any" : DevType(field.TypeName))));
            }
            output.Append("}};\n");
            return output.ToString();
        }

        private const string StoreFieldPrefix = "__st_";

        private void DevDefinition(StringBuilder output, string name, string constant, IEnumerable<string> shape) =>
            output.Append(JsText.Quote(module.GetDisplayTypeName(name))).Append(":[").Append(constant).Append(',')
                .Append(JsText.Quote(string.Join(';', shape))).Append("],");

        private string DevType(string typeName) => module.GetDisplayTypeName(typeName);

        /// <summary>The file that declares global <paramref name="slot"/> (as FletWebEvalSession keys globals).</summary>
        private string DevGlobalFile(int slot)
        {
            int declared = module.DebugInfo.GetGlobalDeclarationInstruction(slot);
            if (declared <= 0 || module.Instructions.Count == 0)
                return "";
            int sourceIndex = module.Instructions[Math.Clamp(declared - 1, 0, module.Instructions.Count - 1)].SourceIndex;
            return sourceIndex >= 0 && sourceIndex < module.Sources.Count ? module.Sources[sourceIndex].FilePath : "";
        }

        // An included module's private variable is "$local:<n>:name": the name is what stays.
        private static string DevPlainName(string name)
        {
            if (!name.StartsWith("$local:", StringComparison.Ordinal))
                return name;
            int colon = name.IndexOf(':', "$local:".Length);
            return colon < 0 ? name : name[(colon + 1)..];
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
