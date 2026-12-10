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
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Platform;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Js.Web;

/// <summary>
/// <c>frog build --target web</c>: a Froglet module compiled to one ES module whose exports are the module's
/// <c>export fun</c>s, the same functions <c>frog build --lib</c> exports to C (FROGLET_SPEC.md §15.3).
/// </summary>
/// <remarks>
/// <para>
/// The module is compiled by the ordinary compiler with a web host (<see cref="FletBuildTarget.Web"/>: std,
/// <c>std.platform</c> answering "web", and <c>name.web.flet</c> files replacing <c>name.flet</c>), then lowered by
/// the typed lowering the C backend uses, so both builds of one source accept the same programs and know the same
/// static types. Each function becomes a JavaScript function, the module's top-level code runs when the module is
/// imported (as a native library runs it when its runtime is created), and only the runtime helpers the code names
/// are linked in.
/// </para>
/// <para>
/// What the web build does not have yet is refused at build time with a FLETJS diagnostic at its source, never
/// emitted wrong: Float and units, closures, classes, try/catch, async, externs, workers and the collections other
/// than List and Map.
/// </para>
/// </remarks>
public static partial class FletWebCompiler
{
    /// <summary>The host a web build compiles with: std exposed globally, std.platform for the web.</summary>
    public static FletHost CreateHost() => CreateHost([]);

    /// <summary>
    /// The web build's host with the providers of the files a module includes by path (a MOSS file's:
    /// <c>include "app.moss" as s;</c>).
    /// </summary>
    public static FletHost CreateHost(IEnumerable<IFletSourceModuleProvider> sourceModuleProviders)
    {
        ArgumentNullException.ThrowIfNull(sourceModuleProviders);
        FletHostBuilder builder = new FletHostBuilder()
            .ForTarget(FletBuildTarget.Web)
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new WebPlatformModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .AddModule(new Froglet.StandardLibrary.Trace.StandardTraceModule());
        foreach (IFletSourceModuleProvider provider in sourceModuleProviders)
            builder.AddSourceModuleProvider(provider);
        return builder.Build();
    }

    /// <summary>
    /// Compiles the file at <paramref name="path"/>, or its <c>.web.flet</c> variant when there is one beside it. With
    /// <paramref name="dev"/>, a dev build: every function, record and enum of the program and the whole runtime are
    /// kept, and the evaluation console's agent is added (froglet-dev.js, <see cref="FletWebEvalSession"/>). A
    /// production build has none of it.
    /// </summary>
    public static FletWebCompilationResult CompileFile(string path, FletHost? host = null, string? entryFunction = null,
        bool dev = false)
    {
        string resolved = FletBuildTargets.ResolveSourceFile(Path.GetFullPath(path), FletBuildTarget.Web);
        return CompileSource(File.ReadAllText(resolved), resolved, host, entryFunction, dev);
    }

    /// <summary>
    /// Compiles Froglet source; <paramref name="filePath"/> is where includes are resolved from. The module's top-level
    /// code runs when it loads, then <paramref name="entryFunction"/> when one is named, as frog run --entry does on
    /// the virtual machine, IL and native: a function called main is not called otherwise. <paramref name="dev"/>: see
    /// <see cref="CompileFile"/>.
    /// </summary>
    public static FletWebCompilationResult CompileSource(string source, string filePath = "<memory>", FletHost? host = null,
        string? entryFunction = null, bool dev = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        host ??= CreateHost();
        FletCompilation compilation = FletCompilation.Create(source, filePath);
        FletCompilationResult compiled = compilation.Compile(host);
        if (!compiled.IsSuccess)
            return new FletWebCompilationResult(null, compiled.Diagnostics, [], filePath);
        FletWebCompilationResult emitted = new Emitter(compiled.Module!, host, compilation.SyntaxTree, entryFunction)
            { Dev = dev }.Emit(compiled.Diagnostics);
        return new FletWebCompilationResult(emitted.JavaScript, emitted.Diagnostics, emitted.Exports, emitted.SourcePath)
        {
            StringConstants = emitted.StringConstants,
            UsesDom = emitted.UsesDom,
            Templates = FletPage.TemplatesOf(compiled.Module!),
            StyleSheets = FletPage.StyleSheetsOf(compiled),
            IsApplication = FletPage.IsApplication(compilation.SyntaxTree)
        };
    }

    private sealed partial class Emitter(BytecodeModule module, FletHost host, SyntaxTree tree, string? entryFunction = null)
    {
        private readonly List<Diagnostic> _diagnostics = [];

        /// <summary>A dev build: see <see cref="CompileFile"/>.</summary>
        public bool Dev { get; init; }

        public FletWebCompilationResult Emit(IReadOnlyList<Diagnostic> compilerDiagnostics)
        {
            _diagnostics.AddRange(compilerDiagnostics);
            List<(string Name, int Id)> exports = FindExports();
            if (HasErrors)
                return Failed();

            FletLoweredModule lowered = FletLoweredModule.Create(module);
            FletFunction initializer = new("$module", 0, Array.Empty<FletParameterInfo>(), 0, FletTypeFacts.Void);
            TypedBytecodeLowerer initializerLowerer = new(lowered, host, typedMaps: true, typedCells: true);
            if (!initializerLowerer.TryLower(initializer, out TypedFunction? typedInitializer, out FletIlFallbackReason? failure))
            {
                Report("FLETJS010", $"The module's top-level code could not be typed for the web build: {failure}", 0, 0);
                return Failed();
            }
            int initializerEnd = lowered.GetExtentEnd(0);
            // The functions are lowered against the global types the C backend decides: a global keeps the type
            // the top-level code gave it only when stored before anything could read it.
            TypedBytecodeLowerer functionLowerer = new(lowered, host,
                FletCCompiler.GlobalTypesForFunctions(module, typedInitializer!.GlobalTypes, initializerEnd),
                typedMaps: true, typedCells: true);
            HashSet<int> reachable = lowered.CollectReachableFunctionIds(initializer);
            foreach ((_, int id) in exports)
                reachable.UnionWith(lowered.CollectReachableFunctionIds(id));
            // A dev build keeps every function an expression typed in the console could call; one the production build
            // would not reach is left out quietly when the web build cannot take it.
            HashSet<int> needed = [.. reachable];
            if (Dev)
                reachable.UnionWith(DevFunctionIds());

            Dictionary<int, TypedFunction> typed = [];
            foreach (int id in reachable.Order())
            {
                if (!functionLowerer.TryLower(module.Functions[id], out TypedFunction? function, out FletIlFallbackReason? reason))
                {
                    if (!needed.Contains(id))
                        continue;
                    FletFunction source = module.Functions[id];
                    Instruction at = module.Instructions[source.EntryPoint];
                    Report("FLETJS010", $"Function '{source.Name}' could not be typed for the web build: {reason}",
                        at.SourceIndex, at.Span.Start, at.Span.Length);
                    continue;
                }
                typed.Add(id, function!);
            }
            if (HasErrors)
                return Failed();

            JsModuleContext context = new(module, host, typed);
            StringBuilder functions = new();
            // FROGLET_JS_FUNCTION_MAP=<file>: each JS function's Froglet name and source (`f117<TAB>renderTree<TAB>file:line`),
            // for reading a browser's profile of the web build, whose functions are named by number. The page is unchanged.
            if (Environment.GetEnvironmentVariable("FROGLET_JS_FUNCTION_MAP") is { Length: > 0 } mapPath)
            {
                StringBuilder map = new();
                foreach (int id in typed.Keys.Order())
                {
                    FletFunction f = module.Functions[id];
                    Instruction first = module.Instructions[f.EntryPoint];
                    string where = "?";
                    if (first.SourceIndex >= 0 && first.SourceIndex < module.Sources.Count)
                    {
                        SourceText text = module.Sources[first.SourceIndex];
                        int line = 0;
                        while (line + 1 < text.LineCount && text.GetLineStart(line + 1) <= first.Span.Start)
                            line++;
                        where = text.FilePath + ":" + (line + 1).ToString(CultureInfo.InvariantCulture);
                    }
                    map.Append(JsFunctionEmitter.FunctionName(id)).Append('\t').Append(f.Name).Append('\t').Append(where).Append('\n');
                }
                File.WriteAllText(mapPath, map.ToString());
            }
            foreach ((int id, TypedFunction function) in typed.OrderBy(entry => entry.Key))
            {
                string? body = Dev && !needed.Contains(id)
                    ? EmitDevBody(context, function)
                    : EmitBody(context, function, function.Function.EntryPoint, function.EndPoint, topLevel: false);
                if (body is null)
                    continue;
                functions.Append("function ").Append(JsFunctionEmitter.FunctionName(id)).Append('(');
                // A closure's cells come first (u0…, what MakeClosure passes), then its parameters.
                List<string> parameterNames = [];
                for (int capture = 0; capture < function.Function.Captures.Count; capture++)
                    parameterNames.Add("u" + capture.ToString(CultureInfo.InvariantCulture));
                for (int parameter = 0; parameter < function.Function.ParameterCount; parameter++)
                    parameterNames.Add("l" + parameter.ToString(CultureInfo.InvariantCulture));
                functions.Append(string.Join(',', parameterNames));
                functions.Append("){\n").Append(body).Append("}\n");
            }
            string? topLevel = EmitBody(context, typedInitializer, 0, initializerEnd, topLevel: true);
            // @compute functions: compiled to WebAssembly, their names rebound to it (Wasm/WasmComputeBuild.cs).
            string? computeBridge = Wasm.WasmComputeBuild.Build(module, host, typed, ReportCompute);

            StringBuilder wrappers = new();
            List<string> exportList = [];
            for (int index = 0; index < exports.Count; index++)
            {
                (string name, int id) = exports[index];
                if (!typed.ContainsKey(id))
                    continue;
                string wrapper = "$x" + index.ToString(CultureInfo.InvariantCulture);
                wrappers.Append(ExportWrapper(context, wrapper, module.Functions[id], id));
                exportList.Add(wrapper == name ? name : wrapper + " as " + name);
            }
            string classes = ClassDefinitions(context, typed);
            if (HasErrors)
                return Failed();
            bool usesDom = context.Needs.Contains("fl");
            if (Dev)
                AddDevDefinitions(context);

            StringBuilder output = new();
            output.Append("// Generated by frog build --target web from ").Append(Path.GetFileName(tree.Text.FilePath))
                .Append(". Do not edit.\n");
            output.Append(JsRuntimeLibrary.Link(Dev ? JsRuntimeLibrary.Names : context.Needs));
            foreach (int record in context.Records)
            {
                output.Append("const R").Append(record.ToString(CultureInfo.InvariantCulture)).Append("={n:")
                    .Append(JsText.Quote(module.GetDisplayTypeName(module.Records[record].Name)))
                    .Append(Dev ? DevFieldNames(module.Records[record].Fields.Select(field => field.Name)) : "")
                    .Append("};\n");
            }
            foreach (int enumeration in context.Enums)
            {
                FletEnumDefinition definition = module.Enums[enumeration];
                output.Append("const N").Append(enumeration.ToString(CultureInfo.InvariantCulture)).Append("={n:")
                    .Append(JsText.Quote(module.GetDisplayTypeName(definition.Name))).Append(",k:[")
                    .Append(string.Join(',', definition.Variants.Select(variant => JsText.Quote(variant.Name))))
                    .Append("]};\n");
            }
            output.Append(context.PredicateDefinitions);
            if (module.GlobalNames.Count > 0)
            {
                output.Append("let ").Append(string.Join(',', Enumerable.Range(0, module.GlobalNames.Count)
                    .Select(global => "g" + global.ToString(CultureInfo.InvariantCulture) + "=null"))).Append(";\n");
            }
            output.Append(context.CellDeclarations());
            output.Append(functions);
            output.Append(computeBridge);
            output.Append(classes);
            output.Append(wrappers);
            if (Dev)
                output.Append(DevAgent(context, usesDom));
            if (!string.IsNullOrWhiteSpace(topLevel))
                output.Append("{\n").Append(topLevel).Append("}\n");
            if (entryFunction is not null)
            {
                int entry = module.Functions.ToList().FindIndex(function => function.Name == entryFunction);
                if (entry < 0 || !typed.ContainsKey(entry) || module.Functions[entry].ParameterCount != 0 ||
                    module.Functions[entry].Captures.Count != 0)
                {
                    Report("FLETJS002", $"--entry names '{entryFunction}', which is not a function of this module " +
                        "that takes no parameters.", 0, 0);
                    return Failed();
                }
                output.Append(JsFunctionEmitter.FunctionName(entry)).Append("();\n");
            }
            // A page's script (std.dom) hands the page runtime its table of listeners: the host's messages reach the
            // script's onMessage listener through it (froglet-page.js).
            if (usesDom)
                exportList.Add("$fl as __froglet");
            // A dev build hands the module that replaces it on a hot reload its way in (froglet-dev.js).
            if (Dev)
                exportList.Add("$dhot as __froglet_dev");
            output.Append("export{").Append(string.Join(',', exportList)).Append("};\n");

            string[] strings = module.Constants.Where(constant => constant.Kind == FletValueKind.String)
                .Select(constant => constant.AsString()).Distinct(StringComparer.Ordinal).ToArray();
            return new FletWebCompilationResult(output.ToString(), _diagnostics, exports.Select(export => export.Name).ToArray(),
                tree.Text.FilePath) { StringConstants = strings, UsesDom = usesDom };
        }

        /// <summary>
        /// The definitions of the classes the code makes instances of: O&lt;id&gt; = {n: its name, a: the names it is
        /// assignable to, f: its fields' defaults, m: its methods by name, each adapted to dynamic arguments}.
        /// </summary>
        private string ClassDefinitions(JsModuleContext context, Dictionary<int, TypedFunction> typed)
        {
            StringBuilder output = new();
            foreach (int id in context.Classes.ToArray())
            {
                FletClass definition = module.Classes[id];
                List<string> defaults = [];
                foreach (FletField field in definition.Fields)
                {
                    string? value = field.DefaultKind switch
                    {
                        FletFieldDefaultKind.EmptyList => "[]",
                        FletFieldDefaultKind.EmptyMap => "new Map",
                        FletFieldDefaultKind.Value => FieldDefault(context, field.DefaultValue),
                        _ => null
                    };
                    if (value is null)
                    {
                        Report("FLETJS002", $"The field '{definition.Name}.{field.Name}': its default ({field.DefaultKind}) is not in the web build yet.", 0, 0);
                        value = "null";
                    }
                    defaults.Add(value);
                }
                List<string> methods = [];
                foreach (FletMethod method in definition.Methods)
                {
                    if (method.Name is "equals" or "hashCode" or "toString")
                    {
                        Report("FLETJS002", $"The class '{definition.Name}' declares the hook '{method.Name}', which the web build does not run yet.", 0, 0);
                        continue;
                    }
                    if (method.FunctionId < 0 || !typed.TryGetValue(method.FunctionId, out TypedFunction? function))
                        continue;
                    methods.Add(JsText.Quote(method.Name) + ":" + MethodAdapter(context, method.FunctionId, function));
                }
                IEnumerable<string> names = new[] { definition.Name }.Concat(definition.AssignableTypeNames).Distinct(StringComparer.Ordinal);
                output.Append("const O").Append(id.ToString(CultureInfo.InvariantCulture))
                    .Append("={n:").Append(JsText.Quote(module.GetDisplayTypeName(definition.Name)))
                    .Append(",a:new Set([").Append(string.Join(',', names.Select(JsText.Quote))).Append("])")
                    .Append(",f:()=>[").Append(string.Join(',', defaults)).Append(']')
                    .Append(definition.IsStruct ? ",s:true" : "")
                    .Append(",m:{").Append(string.Join(',', methods)).Append('}')
                    .Append(Dev ? DevFieldNames(definition.Fields.Select(field => field.Name)) : "").Append("};\n");
            }
            return output.ToString();
        }

        /// <summary>A field's literal default, as a dynamic value (a Float boxed).</summary>
        private static string? FieldDefault(JsModuleContext context, FletValue value) => value.Kind switch
        {
            FletValueKind.Integer => JsText.Int(value.AsInteger()),
            FletValueKind.String => JsText.Quote(value.AsString()),
            FletValueKind.Bool => value.AsBoolean() ? "true" : "false",
            FletValueKind.Null => "null",
            FletValueKind.Float => context.Use("fb") + "(" + JsText.Float(value.AsFloat()) + ")",
            _ => null
        };

        /// <summary>
        /// A method as its class's table holds it: the function itself, or a function taking dynamic arguments that
        /// checks each against the method's own parameter (FLET2005) and hands a Float parameter a raw number, and
        /// gives a raw Float result back boxed.
        /// </summary>
        private string MethodAdapter(JsModuleContext context, int functionId, TypedFunction function)
        {
            FletFunction source = module.Functions[functionId];
            int count = source.ParameterCount;
            bool adapted = false;
            List<string> parameters = [];
            List<string> arguments = [];
            for (int index = 0; index < count; index++)
            {
                string name = "p" + index.ToString(CultureInfo.InvariantCulture);
                parameters.Add(name);
                string argument = name;
                if (index > 0 && index < source.Parameters.Count)
                {
                    FletParameterInfo parameter = source.Parameters[index];
                    string? typeName = parameter.RuntimeTypeName ?? parameter.TypeName;
                    if (!parameter.IsReference && typeName is not null && typeName != FletTypeFacts.Any + "?")
                    {
                        argument = context.Check(argument, typeName, "FLET2005");
                        adapted = true;
                    }
                }
                if (index < function.ParameterTypes.Length && IsRawFloat(function.ParameterTypes[index]))
                {
                    argument = context.Use("fu") + "(" + argument + ")";
                    adapted = true;
                }
                arguments.Add(argument);
            }
            string call = JsFunctionEmitter.FunctionName(functionId) + "(" + string.Join(',', arguments) + ")";
            if (IsRawFloat(function.ReturnType))
            {
                call = context.Use("fb") + "(" + call + ")";
                adapted = true;
            }
            return adapted ? "(" + string.Join(',', parameters) + ")=>" + call : JsFunctionEmitter.FunctionName(functionId);
        }

        private static bool IsRawFloat(IlValueType type) =>
            type.IsNumeric && type.NumericType!.CanonicalName is FletTypeFacts.Float or "Float64";

        private bool HasErrors => _diagnostics.Any(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);

        private FletWebCompilationResult Failed() => new(null, _diagnostics, [], tree.Text.FilePath);

        private string? EmitBody(JsModuleContext context, TypedFunction function, int start, int end, bool topLevel)
        {
            try
            {
                return new JsFunctionEmitter(context, function, start, end, topLevel).EmitBody();
            }
            catch (JsUnsupportedException exception)
            {
                Instruction? at = exception.Instruction;
                if (at is { } instruction)
                    Report(exception.Code, exception.Message, instruction.SourceIndex, instruction.Span.Start, instruction.Span.Length);
                else
                {
                    Instruction entry = module.Instructions[Math.Min(start, module.Instructions.Count - 1)];
                    Report(exception.Code, exception.Message, entry.SourceIndex, entry.Span.Start, entry.Span.Length);
                }
                return null;
            }
        }

        /// <summary>
        /// The exported function as the page calls it: its arguments checked against the declared parameters, as the
        /// C library's wrappers check what a C caller passes, then the function itself.
        /// </summary>
        private string ExportWrapper(JsModuleContext context, string wrapper, FletFunction function, int id)
        {
            StringBuilder code = new();
            List<string> parameters = [];
            List<string> arguments = [];
            for (int index = 0; index < function.ParameterCount; index++)
            {
                FletParameterInfo parameter = function.Parameters[index];
                string name = "a" + index.ToString(CultureInfo.InvariantCulture);
                parameters.Add(name);
                string? typeName = parameter.RuntimeTypeName ?? parameter.TypeName;
                if (parameter.IsReference)
                {
                    Report("FLETJS008", $"The exported function '{function.Name}' takes a ref parameter, which a page cannot pass.",
                        module.Instructions[function.EntryPoint].SourceIndex, module.Instructions[function.EntryPoint].Span.Start);
                    return "";
                }
                try
                {
                    string argument = typeName is null || typeName == FletTypeFacts.Any + "?"
                        ? name
                        : context.Check(name, typeName, "FLET2005");
                    // A Float parameter the typed function holds raw: the page's number (or an Int) as a double.
                    if (context.Functions.TryGetValue(id, out TypedFunction? typed) && index < typed.ParameterTypes.Length &&
                        typed.ParameterTypes[index] is { IsNumeric: true } numeric &&
                        numeric.NumericType!.CanonicalName is FletTypeFacts.Float or "Float64")
                    {
                        argument = context.Use("fu") + "(" + argument + ")";
                    }
                    arguments.Add(argument);
                }
                catch (JsUnsupportedException exception)
                {
                    Report(exception.Code, exception.Message, module.Instructions[function.EntryPoint].SourceIndex,
                        module.Instructions[function.EntryPoint].Span.Start);
                    return "";
                }
            }
            code.Append("const ").Append(wrapper).Append("=(").Append(string.Join(',', parameters)).Append(")=>")
                .Append(JsFunctionEmitter.FunctionName(id)).Append('(').Append(string.Join(',', arguments)).Append(");\n");
            return code.ToString();
        }

        /// <summary>The <c>export fun</c>s of the entry file, by the name the page calls them.</summary>
        private List<(string Name, int Id)> FindExports()
        {
            FletCLibraryExports exports = FletCLibraryExports.FromSyntax(tree);
            List<(string Name, int Id)> found = [];
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (FletCLibraryExport export in exports.Functions)
            {
                if (export.IsMember || export.IsExtern)
                    continue;
                string name = export.Name.Split('(')[0];
                if (export.IsGeneric || export.IsAsync)
                {
                    ReportLine("FLETJS008",
                        $"The exported function '{name}' is {(export.IsGeneric ? "generic" : "async")}: the web build exports plain functions.",
                        export.Line);
                    continue;
                }
                if (!names.Add(name))
                {
                    ReportLine("FLETJS008",
                        $"The exported function '{name}' is overloaded: a JavaScript export has one name per function.",
                        export.Line);
                    continue;
                }
                int id = -1;
                for (int index = 0; index < module.Functions.Count; index++)
                {
                    FletFunction function = module.Functions[index];
                    if (function.Name == export.Name && function.EntryPoint >= 0 &&
                        function.EntryPoint < module.Instructions.Count &&
                        module.Instructions[function.EntryPoint].SourceIndex == 0)
                    {
                        id = index;
                        break;
                    }
                }
                if (id < 0)
                {
                    ReportLine("FLETJS008", $"The exported function '{name}' was not found in the compiled module.", export.Line);
                    continue;
                }
                found.Add((name, id));
            }
            return found;
        }

        private void Report(string code, string message, int sourceIndex, int start, int length = 0)
        {
            SourceText text = sourceIndex >= 0 && sourceIndex < module.Sources.Count ? module.Sources[sourceIndex] : tree.Text;
            start = Math.Clamp(start, 0, text.Length);
            length = Math.Clamp(length, 0, text.Length - start);
            _diagnostics.Add(new Diagnostic(code, message, text.FilePath, new TextSpan(start, length), text.GetPosition(start)));
        }

        private void ReportCompute(string code, string message, int sourceIndex, TextSpan span, bool warning)
        {
            Report(code, message, sourceIndex, span.Start, span.Length);
            if (warning)
                _diagnostics[^1] = _diagnostics[^1] with { Severity = FletDiagnosticSeverity.Warning };
        }

        private void ReportLine(string code, string message, int line)
        {
            SourceText text = tree.Text;
            int start = 0;
            for (int current = 1; current < line && start < text.Length; start++)
            {
                if (text[start] == '\n')
                    current++;
            }
            Report(code, message, 0, start);
        }
    }
}

/// <summary>The ES module of a web build, or why there is none.</summary>
public sealed class FletWebCompilationResult
{
    internal FletWebCompilationResult(string? javaScript, IReadOnlyList<Diagnostic> diagnostics, IReadOnlyList<string> exports,
        string sourcePath)
    {
        JavaScript = javaScript;
        Diagnostics = diagnostics.ToArray();
        Exports = exports;
        SourcePath = sourcePath;
    }

    /// <summary>The ES module, or null when the build failed.</summary>
    public string? JavaScript { get; }

    /// <summary>The compiler's diagnostics and the web build's own (FLETJS…).</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>The names the module exports, in source order.</summary>
    public IReadOnlyList<string> Exports { get; }

    /// <summary>The source compiled: the entry file, or its .web.flet variant.</summary>
    public string SourcePath { get; }

    /// <summary>The module's string constants: what the page runtime's tree-shaking looks for (effect names).</summary>
    public IReadOnlyList<string> StringConstants { get; init; } = [];

    /// <summary>Whether the module is a std.dom script (it exports __froglet), rather than a logic returning effects.</summary>
    public bool UsesDom { get; init; }

    /// <summary>The templates the module's markup clones (its .fletx files'), which its page must hold: id to HTML.</summary>
    public IReadOnlyDictionary<string, string> Templates { get; init; } = new Dictionary<string, string>();

    /// <summary>The style sheets of the module's style modules (a .moss file's CSS): file name (<c>app.css</c>) to text.</summary>
    public IReadOnlyDictionary<string, string> StyleSheets { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether the entry is an application: a .fletx file exporting the root component, whose page the build writes.</summary>
    public bool IsApplication { get; init; }

    /// <summary>Whether JavaScript was emitted.</summary>
    public bool IsSuccess => JavaScript is not null;
}

/// <summary>
/// The natives only a web build's host has: <c>webplatform.form()</c>, through which <c>std.platform</c> asks the
/// browser for the device's form. Compiled to JavaScript, never called on the virtual machine.
/// </summary>
public sealed class WebPlatformModule : IFletModule
{
    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(StandardPlatformModule.WebHostModule, new Version(1, 0, 0), FletApiVersion.V1);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module) =>
        module.NativeFunction("form", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromString("desktop")),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface("The device's form in a browser: \"desktop\" or \"mobile\".", FletTypeFacts.String, []));
}
