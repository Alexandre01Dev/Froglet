using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.Compilation.C;

/// <summary>One exported Froglet function and the C function that calls it.</summary>
/// <param name="FrogletName">The function's Froglet name.</param>
/// <param name="Symbol">The exported C symbol.</param>
/// <param name="Prototype">Its C prototype as the header declares it, without the export macro.</param>
public sealed record FletCLibraryFunction(string FrogletName, string Symbol, string Prototype)
{
    /// <summary>
    /// The bytecode name of the Froglet function the wrapper calls: the export's own, or for a class member its glue
    /// function's (<see cref="FletCLibraryExports.Glue"/>), which the virtual machine can call too.
    /// </summary>
    public string FunctionName { get; init; } = FrogletName;
}

/// <summary>
/// A Froglet module compiled as a C library (<c>frog build --lib</c>): a public header, and one translation unit
/// holding the compiled module and the exported functions, which includes CCMEL, the native runtime, from the
/// <see cref="SupportFiles"/> written beside it.
/// </summary>
public sealed class FletCLibraryResult
{
    internal FletCLibraryResult(
        string name,
        string? header,
        string? source,
        IReadOnlyList<string> symbols,
        IReadOnlyList<FletCLibraryFunction> functions,
        IReadOnlyList<FletCFallbackReason> diagnostics,
        IReadOnlyList<string> nativeLibraries,
        IReadOnlyList<FletCFallbackReason>? warnings = null)
    {
        Warnings = warnings ?? [];
        Name = name;
        // The renderers mix '\n' with AppendLine, which is "\r\n" on Windows: the files are the same bytes everywhere.
        // Only "\r\n" is undone: ReplaceLineEndings would also rewrite a U+2028 or U+0085 inside a string literal.
        Header = header?.Replace("\r\n", "\n", StringComparison.Ordinal);
        Source = source?.Replace("\r\n", "\n", StringComparison.Ordinal);
        ExportedSymbols = symbols;
        Functions = functions;
        Diagnostics = diagnostics;
        NativeLibraries = nativeLibraries;
    }

    /// <summary>The library's C name: the prefix of every symbol and the stem of every file.</summary>
    public string Name { get; }

    /// <summary>The public header, <c>&lt;name&gt;.h</c>, or null when the library could not be built.</summary>
    public string? Header { get; }

    /// <summary>The library's one translation unit, <c>&lt;name&gt;.c</c>, which includes the header.</summary>
    public string? Source { get; }

    /// <summary>Every symbol the library exports, sorted; nothing else is visible from outside it.</summary>
    public IReadOnlyList<string> ExportedSymbols { get; }

    /// <summary>The exported Froglet functions and their C wrappers, in source order.</summary>
    public IReadOnlyList<FletCLibraryFunction> Functions { get; }

    /// <summary>Why the library could not be built: one entry per signature that cannot cross the C ABI, and so on.</summary>
    public IReadOnlyList<FletCFallbackReason> Diagnostics { get; }

    /// <summary>
    /// What is exported but left out of the library, each named (FLETC1518): a class member that cannot cross, an
    /// exported struct or variable. The library is built without them; the header lists them too.
    /// </summary>
    public IReadOnlyList<FletCFallbackReason> Warnings { get; }

    /// <summary>The libraries the module's <c>extern</c> functions come from, which a program linking it needs too.</summary>
    public IReadOnlyList<string> NativeLibraries { get; }

    /// <summary>Whether the header and the source were produced.</summary>
    public bool IsSuccess => Source is not null;

    /// <summary>The header's file name.</summary>
    public string HeaderFileName => Name + ".h";

    /// <summary>The source's file name.</summary>
    public string SourceFileName => Name + ".c";

    /// <summary>
    /// The files the source includes beside the header, by name: CCMEL's header, its library boundary and its
    /// translation unit. Write them next to <see cref="SourceFileName"/>, and compile that one file.
    /// </summary>
    public static IReadOnlyDictionary<string, string> SupportFiles { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["froglet-rt.h"] = FletCCompiler.RuntimeHeaderSource,
        ["froglet-rt-lib.h"] = FletCCompiler.RuntimeLibrarySource,
        ["froglet-rt.c"] = FletCCompiler.RuntimeSource
    };
}

/// <summary>
/// The C ABI of a Froglet library: which exported signatures cross it and how, the public header, and the wrappers
/// that turn a C call into a call of the compiled function. Docs/froglet/c-abi.md is the contract this implements.
/// </summary>
/// <remarks>
/// <para>
/// The compiled functions keep the ABI the C backend gives them inside a unit — a record by value as its value
/// struct, a String as a counted value, a failure in a <c>FrogletStatus</c> — because that is what lets clang
/// inline them into their callers. Each export gets a wrapper with the public ABI instead: C types only, a status
/// returned, the result through an out pointer, and every value the caller hands over checked before Froglet code
/// sees it. The wrapper is static-inline-sized work around a static function, so clang inlines the function into
/// it and the boundary costs the conversions and nothing else.
/// </para>
/// <para>
/// Everything that can be refused is refused while compiling, with a FLETC1515 naming the function and the
/// parameter: a library whose header compiles is one whose every function can be called.
/// </para>
/// </remarks>
public static class FletCLibrary
{
    /// <summary>The ABI version the header states; it changes when a library built before would break.</summary>
    public const int AbiVersion = 2;

    /// <summary>The code of every <c>&lt;LIB&gt;_MISUSE</c>: the caller broke the ABI's contract (FROGLET_LIB_MISUSE_CODE).</summary>
    public const string MisuseCode = "FLETC1517";

    /// <summary>Compiles <paramref name="module"/>'s exports, which <paramref name="entry"/> declares, as a C library.</summary>
    /// <param name="module">The compiled module.</param>
    /// <param name="entry">The entry file's syntax, where the exports and their doc comments are.</param>
    /// <param name="name">The library's C name, a C identifier: see <see cref="TryNormalizeName"/>.</param>
    /// <param name="host">The host the module was compiled with.</param>
    /// <param name="sourceName">The file name the generated files mention; never a full path, so output is reproducible.</param>
    public static FletCLibraryResult Compile(
        BytecodeModule module, SyntaxTree entry, string name, FletHost? host = null, string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(entry);
        return Compile(module, FletCLibraryExports.FromSyntax(entry), name, host, sourceName);
    }

    /// <summary>
    /// Compiles a module's source as a C library, members of exported classes included: the module is compiled, then
    /// compiled again with the glue functions its exported classes need (<see cref="FletCLibraryExports.Glue"/>),
    /// which is what <c>frog build --lib</c> does. <paramref name="compilation"/> is the module's compilation: when it
    /// failed, the library is not built and its diagnostics are the module's own.
    /// </summary>
    public static FletCLibraryResult CompileSource(string source, string filePath, string name, FletHost host,
        out FletCompilationResult compilation, string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(host);
        long phase = System.Diagnostics.Stopwatch.GetTimestamp();
        FletCompilation plain = FletCompilation.Create(source, filePath);
        compilation = plain.Compile(host);
        PhaseTime("Froglet front end", ref phase);
        if (!compilation.IsSuccess)
            return Failed(name);
        FletCLibraryExports exports = FletCLibraryExports.FromSyntax(plain.SyntaxTree);
        if (exports.Glue.Length > 0)
        {
            if (compilation.Module!.Functions.Any(function =>
                    function.Name.StartsWith(FletCLibraryExports.GluePrefix, StringComparison.Ordinal)))
            {
                return Failed(name, new FletCFallbackReason("FLETC1516",
                    $"A function of the module is named with '{FletCLibraryExports.GluePrefix}', which frog build --lib keeps " +
                    "for the functions that call an exported class's members."));
            }
            FletCompilationResult glued = FletCompilation.Create(source + "\n\n" + exports.Glue, filePath).Compile(host);
            if (!glued.IsSuccess)
            {
                return Failed(name, new FletCFallbackReason("FLETC1516",
                    "The functions that call the exported classes' members did not compile, which is a defect of frog " +
                    "build --lib: " + string.Join("; ", glued.Diagnostics.Select(diagnostic => diagnostic.ToString()))));
            }
            compilation = glued;
            PhaseTime("Froglet front end again, with the exports' glue", ref phase);
        }
        FletCLibraryResult result = Compile(compilation.Module!, exports, name, host, sourceName ?? Path.GetFileName(filePath));
        PhaseTime("C emission", ref phase);
        return result;
    }

    /// <summary>FROGLET_PHASE_TIMES=1: how long each phase of a library's compilation took, on stderr.</summary>
    internal static void PhaseTime(string phase, ref long start)
    {
        if (Environment.GetEnvironmentVariable("FROGLET_PHASE_TIMES") == "1")
            Console.Error.WriteLine($"phase {phase}: {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms");
        start = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    /// <summary>Compiles the given exports of <paramref name="module"/> as a C library.</summary>
    public static FletCLibraryResult Compile(
        BytecodeModule module, FletCLibraryExports exports, string name, FletHost? host = null, string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(exports);
        if (!IsIdentifier(name))
        {
            return Failed(name, new FletCFallbackReason("FLETC1516",
                $"'{name}' cannot name a C library: use letters, digits and '_', not starting with a digit, and not " +
                "a C keyword or the runtime's own prefix (flet, froglet)."));
        }
        return new CLibraryWriter(module, exports, name, host, sourceName).Write();
    }

    /// <summary>
    /// A library name made from a file or package name: lower case, every character other than a letter or a digit
    /// becomes '_', and a leading digit gets an '_' before it. Null when nothing usable is left.
    /// </summary>
    public static string? TryNormalizeName(string text)
    {
        StringBuilder builder = new(text.Length + 1);
        foreach (char character in text)
            builder.Append(char.IsAsciiLetterOrDigit(character) ? char.ToLowerInvariant(character) : '_');
        string name = builder.ToString().Trim('_');
        if (name.Length == 0)
            return null;
        return char.IsAsciiDigit(name[0]) ? "_" + name : name;
    }

    /// <summary>Whether <paramref name="name"/> can name a library: a C identifier of at most 64 characters, not a keyword.</summary>
    public static bool IsValidName(string name) => IsIdentifier(name);

    /// <summary>
    /// Whether <paramref name="symbol"/> can be an <c>@symbol</c>: a C identifier of at most 128 characters, not a
    /// keyword, not starting with the runtime's prefixes.
    /// </summary>
    public static bool IsValidSymbol(string symbol) =>
        symbol.Length is > 0 and <= 128 && (char.IsAsciiLetter(symbol[0]) || symbol[0] == '_') &&
        symbol.All(character => char.IsAsciiLetterOrDigit(character) || character == '_') && !CKeywords.Contains(symbol) &&
        !IsRuntimePrefix(symbol) && !symbol.StartsWith("__", StringComparison.Ordinal);

    internal static bool IsIdentifier(string name) =>
        name.Length is > 0 and <= 64 && (char.IsAsciiLetter(name[0]) || name[0] == '_') &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_') && !CKeywords.Contains(name) &&
        !IsRuntimePrefix(name);

    /// <summary>
    /// The runtime's own prefixes, in either case: a library named <c>froglet</c> would declare <c>FROGLET_OK</c>
    /// and <c>froglet_retain</c>, which CCMEL already does.
    /// </summary>
    private static bool IsRuntimePrefix(string name)
    {
        string lower = name.ToLowerInvariant();
        return lower is "flet" or "froglet" || lower.StartsWith("flet_", StringComparison.Ordinal) ||
            lower.StartsWith("froglet_", StringComparison.Ordinal);
    }

    internal static FletCLibraryResult Failed(string name, params FletCFallbackReason[] reasons) =>
        new(name, null, null, [], [], reasons, []);

    /// <summary>The words C and C++ reserve, which no generated identifier may be.</summary>
    internal static readonly HashSet<string> CKeywords = new(StringComparer.Ordinal)
    {
        "auto", "break", "case", "char", "const", "continue", "default", "do", "double", "else", "enum", "extern",
        "float", "for", "goto", "if", "inline", "int", "long", "register", "restrict", "return", "short", "signed",
        "sizeof", "static", "struct", "switch", "typedef", "union", "unsigned", "void", "volatile", "while", "bool",
        "true", "false", "alignas", "alignof", "asm", "catch", "class", "const_cast", "constexpr", "decltype",
        "delete", "dynamic_cast", "explicit", "export", "friend", "mutable", "namespace", "new", "noexcept",
        "nullptr", "operator", "private", "protected", "public", "reinterpret_cast", "static_assert",
        "static_cast", "template", "this", "thread_local", "throw", "try", "typeid", "typename", "using",
        "virtual", "wchar_t", "and", "or", "not", "xor", "NULL", "main"
    };
}

/// <summary>Writes one library: maps every exported signature, then renders the header and the source.</summary>
internal sealed class CLibraryWriter
{
    private enum Kind
    {
        Scalar,
        String,
        Record,
        Enum,
        Handle
    }

    /// <summary>
    /// How one Froglet type crosses the ABI. <c>Internal</c> is the compiled function's C type for it, which the
    /// wrapper converts to and from; <c>Sum</c> is set when that is a value struct.
    /// </summary>
    private sealed record Mapping(Kind Kind, string FrogletType, string PublicType, string Internal, int RecordId = -1,
        int EnumId = -1, int HandleIndex = -1, CValueModel.SumLayout? Sum = null);

    /// <summary>A Result return: the Ok type's mapping, and the representation of the whole Result.</summary>
    private sealed record ResultShape(Mapping Ok, string Internal, CValueModel.SumLayout? Layout, int EnumId, int OkVariant,
        int ErrVariant);

    private sealed record Parameter(string FrogletName, string CName, Mapping Type);

    private sealed record Function(
        FletCLibraryExport Export, int Id, string Symbol, Parameter[] Parameters, Mapping? Return, ResultShape? Result,
        string FrogletSignature);

    private sealed record HandleType(string FrogletType, string CName, int ClassId);

    private readonly BytecodeModule _module;
    private readonly FletCLibraryExports _exports;
    private readonly string _name;
    private readonly string _macro;
    private readonly FletHost? _host;
    private readonly string _sourceName;
    private readonly uint _magic;
    private readonly List<FletCFallbackReason> _diagnostics = [];
    private readonly List<FletCFallbackReason> _warnings = [];
    private readonly HashSet<string> _headerOnly = new(StringComparer.Ordinal);
    private readonly List<HandleType> _handles = [];
    private readonly List<int> _records = [];
    private readonly List<int> _enums = [];
    private readonly HashSet<string> _sumUses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _symbols = new(StringComparer.Ordinal);
    /* A page script (std.dom): the library exports _dom_attach, _dom_dispatch, _dom_message and _dom_forget (FletCDom.cs). */
    private bool _usesDom;
    /* std.json: its values live for one exported call, so every entry point lets the previous call's go. */
    private bool _usesJson;

    internal CLibraryWriter(BytecodeModule module, FletCLibraryExports exports, string name, FletHost? host, string? sourceName)
    {
        _module = module;
        _exports = exports;
        _name = name;
        _macro = name.ToUpperInvariant();
        _host = host;
        _sourceName = sourceName ?? name + ".flet";
        // Per library, so a handle or a runtime of another Froglet library in the same process is refused.
        uint hash = 2166136261u;
        foreach (char character in name)
            hash = (hash ^ character) * 16777619u;
        _magic = hash | 1u;
    }

    private uint HandleMagic => _magic ^ 0x484E444Cu;

    internal FletCLibraryResult Write()
    {
        if (_exports.Problems.Count > 0)
            return FletCLibrary.Failed(_name, [.. _exports.Problems]);
        _warnings.AddRange(_exports.LeftOut);
        // The functions the library exports, by id: a function is the module's own when its code is the entry file's.
        List<(FletCLibraryExport Export, int Id)> exported = [];
        foreach (FletCLibraryExport export in _exports.Functions)
        {
            if (export.IsExtern)
                continue;
            string where = Where(export, export.Name);
            if (export.IsGeneric)
            {
                Refuse($"{where} is generic: a C symbol has one signature. Export a function for each type instead.");
                continue;
            }
            if (export.IsAsync)
            {
                Refuse($"{where} is async: its result is a Future, which no C caller can await. Export a function " +
                    "that does the work synchronously.");
                continue;
            }
            int id = FindFunction(export.Name);
            if (id < 0)
            {
                Refuse(export.IsMember
                    ? $"{where} needs the glue functions FletCLibrary.CompileSource compiles with the module (frog build " +
                      "--lib does): this module was compiled without them."
                    : $"{where} was not found in the compiled module.");
                continue;
            }
            exported.Add((export, id));
        }
        if (exported.Count == 0 && _diagnostics.Count == 0)
        {
            return FletCLibrary.Failed(_name, new FletCFallbackReason("FLETC1516",
                $"'{_sourceName}' exports no function: a library needs at least one 'export fun' or an exported class."));
        }
        if (_diagnostics.Count > 0)
            return FletCLibrary.Failed(_name, [.. _diagnostics]);

        CLibraryUnit unit = new(exported.Select(entry => entry.Id).ToHashSet());
        // The variant tables the wrappers read a boxed Result or enum with, decided from the declarations alone.
        foreach ((_, int id) in exported)
            NoteSumUses(_module.Functions[id].ReturnTypeName);
        unit.SumUses.UnionWith(_sumUses);
        long profile = System.Diagnostics.Stopwatch.GetTimestamp();
        FletCCompiler compiler = new(_module, _host);
        FletCLibrary.PhaseTime("C lowered module", ref profile);
        FletCCompilationResult compiled = compiler.CompileLibrary(unit);
        FletCLibrary.PhaseTime("C unit", ref profile);
        if (!compiled.IsSuccess)
        {
            string names = string.Join(", ", exported.Select(entry => entry.Export.Name));
            return FletCLibrary.Failed(_name, compiled.FailureReason! with
            {
                Message = compiled.FailureReason!.Message +
                    (compiled.FailureReason!.Where is { } stoppedAt ? $" At {stoppedAt}." : "") +
                    $" (while compiling the library's functions {names} natively; frog run --native refuses the same)"
            });
        }

        List<Function> functions = [];
        foreach ((FletCLibraryExport export, int id) in exported)
        {
            if (!unit.Signatures.TryGetValue(id, out CFunctionSignature? signature))
            {
                Refuse($"The exported function '{export.Name}' was not compiled into the library.");
                continue;
            }
            int refusals = _diagnostics.Count;
            if (TryMapFunction(export, id, signature) is { } function)
            {
                functions.Add(function);
            }
            else if (export.IsMember)
            {
                // A member that cannot cross is left out of its class, said so, and the rest of the library is built.
                foreach (FletCFallbackReason reason in _diagnostics.Skip(refusals).ToArray())
                    _warnings.Add(new FletCFallbackReason("FLETC1518", "Left out of the C library: " + reason.Message));
                _diagnostics.RemoveRange(refusals, _diagnostics.Count - refusals);
            }
        }
        RegisterExportedTypes();
        _usesDom = compiled.Source!.Contains("#define " + FletCDom.Marker + " 1", StringComparison.Ordinal);
        _usesJson = compiled.Source.Contains("#define FROGLET_JSON_RT 1", StringComparison.Ordinal);
        ReserveSymbols(functions);
        if (_diagnostics.Count > 0)
            return FletCLibrary.Failed(_name, [.. _diagnostics]);

        string header = RenderHeader(functions);
        string source = RenderSource(compiled.Source!, functions);
        return new FletCLibraryResult(
            _name,
            header,
            source,
            _symbols.Keys.Where(symbol => !_headerOnly.Contains(symbol)).Order(StringComparer.Ordinal).ToArray(),
            functions.Select(function => new FletCLibraryFunction(
                    function.Export.Description is { } description ? Shown(description) : function.Export.Name,
                    function.Symbol, Prototype(function))
                { FunctionName = function.Export.Name }).ToArray(),
            [],
            compiled.NativeLibraries,
            [.. _warnings]);
    }

    /// <summary>How a diagnostic names an export: "The exported function 'area' (line 3)", "The method 'Point.scale(…)'".</summary>
    private static string Where(FletCLibraryExport export, string functionName) => export.Description is { } description
        ? $"{char.ToUpperInvariant(description[0])}{description[1..]} (line {export.Line})"
        : $"The exported function '{functionName}' (line {export.Line})";

    /// <summary>The name inside a description: "the method 'Point.scale(by: Float)'" is "Point.scale(by: Float)".</summary>
    private static string Shown(string description)
    {
        int open = description.IndexOf('\'');
        return open >= 0 && description.EndsWith('\'') ? description[(open + 1)..^1] : description;
    }

    /// <summary>
    /// The exported classes, records and enums, declared in the header even when no function names them: a class or
    /// any other record or enum as a handle type, a record of scalars as its struct, an enum without payloads as its
    /// constants.
    /// </summary>
    private void RegisterExportedTypes()
    {
        foreach (string type in _exports.Classes)
        {
            int classId = IndexOfClass(type);
            if (classId >= 0)
                RegisterHandle(type, classId);
        }
        foreach (string type in _exports.Types)
        {
            int enumId = IndexOfEnum(type);
            if (enumId >= 0)
            {
                if (_module.Enums[enumId].Variants.All(variant => variant.PayloadTypes.Count == 0))
                    RegisterEnum(enumId);
                else
                    RegisterHandle(type, -1);
                continue;
            }
            int recordId = CValueModel.TryGetByValueRecord(_module, IlValueType.FromDynamic(type));
            if (recordId >= 0)
                RegisterRecord(recordId);
            else if (CValueModel.TryResolveRecordByDisplayName(_module, type, out _))
                RegisterHandle(type, -1);
        }
    }

    /// <summary>Every (subclass, base) pair of handle types: a subclass handle is the base's, converted without a cast.</summary>
    private IEnumerable<(HandleType Sub, HandleType Base)> Upcasts() =>
        from sub in _handles
        where sub.ClassId >= 0
        from @base in _handles
        where !ReferenceEquals(sub, @base) && _module.Classes[sub.ClassId].IsAssignableTo(@base.FrogletType)
        select (sub, @base);

    private static string UpcastName(HandleType sub, HandleType @base) => $"{sub.CName}_as_{CIdentifier(@base.FrogletType)}";

    private void Refuse(string message) => _diagnostics.Add(new FletCFallbackReason("FLETC1515", message));

    private int FindFunction(string name)
    {
        for (int index = 0; index < _module.Functions.Count; index++)
        {
            FletFunction function = _module.Functions[index];
            if (!string.Equals(function.Name, name, StringComparison.Ordinal))
                continue;
            if (function.EntryPoint >= 0 && function.EntryPoint < _module.Instructions.Count &&
                _module.Instructions[function.EntryPoint].SourceIndex == 0)
                return index;
        }
        return -1;
    }

    // ───────────────────────────── the mapping ─────────────────────────────

    private void NoteSumUses(string? typeName)
    {
        if (typeName is null)
            return;
        if (FletTypeFacts.TryGetResultTypes(typeName, out string ok, out _))
        {
            int result = IndexOfEnum(FletTypeFacts.Result);
            if (result >= 0)
                _sumUses.Add(CValueModel.VariantTableUse(result));
            NoteSumUses(ok);
            return;
        }
        int enumId = IndexOfEnum(typeName);
        if (enumId >= 0)
            _sumUses.Add(CValueModel.VariantTableUse(enumId));
    }

    private int IndexOfEnum(string name)
    {
        for (int index = 0; index < _module.Enums.Count; index++)
        {
            if (string.Equals(_module.Enums[index].Name, name, StringComparison.Ordinal))
                return index;
        }
        return -1;
    }

    private Function? TryMapFunction(FletCLibraryExport export, int id, CFunctionSignature signature)
    {
        FletFunction function = _module.Functions[id];
        string frogletSignature = export.Signature ?? $"fun {FletOverloadNames.SourceName(function.Name)}(" +
            string.Join(", ", function.Parameters.Select(parameter => $"{parameter.Name}: {parameter.TypeName ?? "?"}")) +
            ")" + (function.ReturnTypeName is { } returned && returned != FletTypeFacts.Void ? $": {returned}" : "");
        string where = Where(export, function.Name);
        bool mapped = true;
        // The wrapper's own names, which a parameter must not shadow.
        HashSet<string> taken = new(StringComparer.Ordinal) { "runtime", "result", "state", "outcome", "status" };
        Parameter[] parameters = new Parameter[function.Parameters.Count];
        for (int index = 0; index < parameters.Length; index++)
        {
            FletParameterInfo parameter = function.Parameters[index];
            string described = $"{where}: parameter '{parameter.Name}'";
            if (parameter.IsReference)
            {
                Refuse($"{described} is a 'ref' parameter; C passes values, so export a function that returns the " +
                    "new value instead.");
                mapped = false;
                continue;
            }
            if (parameter.TypeName is null)
            {
                Refuse($"{described} has no declared type, and a C signature needs one: write '{parameter.Name}: Int', " +
                    "or the type it takes.");
                mapped = false;
                continue;
            }
            if (TryMap(parameter.TypeName, signature.ParameterCTypes[index], signature.ParameterRecords[index],
                    described, out Mapping? type) is false)
            {
                mapped = false;
                continue;
            }
            string cName = CIdentifier(parameter.Name);
            if (cName.StartsWith("flet_", StringComparison.Ordinal) || cName.StartsWith("froglet_", StringComparison.Ordinal))
                cName = "p_" + cName;
            cName = UniqueName(cName, taken);
            if (type!.Kind == Kind.String)
                taken.Add(cName + "_length");
            parameters[index] = new Parameter(parameter.Name, cName, type);
        }

        Mapping? returnType = null;
        ResultShape? result = null;
        string? returnName = function.ReturnTypeName;
        string describedReturn = $"{where}: its return type";
        if (returnName is null && signature.ReturnCType != "void")
        {
            Refuse($"{describedReturn} is not declared, and a C signature needs one: write ': Int', or the type it returns.");
            mapped = false;
        }
        else if (returnName is not null && returnName != FletTypeFacts.Void)
        {
            if (FletTypeFacts.TryGetResultTypes(returnName, out string okType, out _))
            {
                result = TryMapResult(returnName, okType, signature.ReturnCType, describedReturn);
                mapped &= result is not null;
            }
            else if (TryMap(returnName, signature.ReturnCType, signature.ReturnRecord, describedReturn,
                         out returnType) is false)
            {
                mapped = false;
            }
        }

        if (!mapped)
            return null;
        // An overload's symbol carries a readable suffix from its parameter types: area(Circle) is <lib>_area_circle.
        string symbol = export.Symbol ?? $"{_name}_{CIdentifier(export.MemberSymbol ?? FletOverloadNames.ReadableIdentifier(function.Name))}";
        if (export.Symbol is not null && !FletCLibrary.IsValidSymbol(export.Symbol))
        {
            _diagnostics.Add(new FletCFallbackReason("FLETC1516",
                $"The @symbol(\"{export.Symbol}\") on line {export.SymbolLine} is not a symbol a library can export: use " +
                "letters, digits and '_', not starting with a digit or '__', not a C keyword or the runtime's prefix (flet, froglet)."));
            return null;
        }
        return new Function(export, id, symbol, parameters, returnType, result, frogletSignature);
    }

    /// <summary>
    /// How a Froglet type crosses, given the compiled function's own C type for it; false, with FLETC1515 recorded,
    /// when it cannot.
    /// </summary>
    private bool TryMap(string typeName, string internalType, int recordId, string where, out Mapping? mapping)
    {
        mapping = null;
        if (typeName.EndsWith('?') || FletTypeFacts.TryGetOptionalValueType(typeName, out _))
        {
            Refuse($"{where} is '{typeName}', a nullable type, which has no C mapping yet: a handle would be NULL, a " +
                "scalar would need a flag beside it. Export a function taking or returning the type itself.");
            return false;
        }
        if (recordId >= 0)
        {
            RegisterRecord(recordId);
            mapping = new Mapping(Kind.Record, typeName, RecordCName(recordId), internalType, RecordId: recordId);
            return true;
        }
        if (IsScalar(internalType))
        {
            mapping = new Mapping(Kind.Scalar, typeName, internalType, internalType);
            return true;
        }
        if (typeName == FletTypeFacts.String && internalType == "FrogletValue")
        {
            mapping = new Mapping(Kind.String, typeName, "", internalType);
            return true;
        }
        if (FletTypeFacts.TryGetResultTypes(typeName, out _, out _))
        {
            Refuse($"{where} is '{typeName}': a Result crosses the C ABI only as a return type, where Err becomes the " +
                "status <LIB>_ERR and its message.");
            return false;
        }

        int enumId = IndexOfEnum(typeName);
        if (enumId >= 0)
        {
            CValueModel.SumLayout? layout = CValueModel.TryGetSumLayoutByCName(_module, internalType);
            if (layout is not null && _module.Enums[enumId].Variants.All(variant => variant.PayloadTypes.Count == 0))
            {
                RegisterEnum(enumId);
                mapping = new Mapping(Kind.Enum, typeName, EnumCName(enumId), internalType, EnumId: enumId, Sum: layout);
                return true;
            }
            if (layout is not null || internalType == "FrogletValue")
            {
                _sumUses.Add(CValueModel.VariantTableUse(enumId));
                mapping = new Mapping(Kind.Handle, typeName, HandleCName(typeName, -1), internalType, EnumId: enumId,
                    HandleIndex: RegisterHandle(typeName, -1), Sum: layout);
                return true;
            }
        }

        int classId = IndexOfClass(typeName);
        if (classId >= 0 && _module.Classes[classId].IsStruct)
        {
            Refuse($"{where} is the struct '{typeName}', which is copied on every assignment; a handle cannot " +
                "copy it. Export a class, or a record of scalars, instead.");
            return false;
        }
        if (internalType == "FrogletValue")
        {
            if (classId >= 0 || CValueModel.TryResolveRecordByDisplayName(_module, typeName, out _) ||
                FletTypeFacts.TryGetListElementType(typeName, out _) || typeName == "List" ||
                typeName.StartsWith("Map<", StringComparison.Ordinal) || typeName == "Map" ||
                typeName.StartsWith("Set<", StringComparison.Ordinal))
            {
                mapping = new Mapping(Kind.Handle, typeName, HandleCName(typeName, classId), internalType,
                    HandleIndex: RegisterHandle(typeName, classId));
                return true;
            }
        }

        Refuse($"{where} is '{typeName}', which has no C mapping: scalars, String, records, enums, classes, lists " +
            "and maps cross the C ABI (Docs/froglet/c-abi.md); Any, function values and other types do not yet.");
        return false;
    }

    /// <summary>A Result return: its Ok type, held as the Result's value struct or as a boxed enum.</summary>
    private ResultShape? TryMapResult(string resultType, string okType, string internalType, string where)
    {
        int enumId = IndexOfEnum(FletTypeFacts.Result);
        if (enumId < 0)
        {
            Refuse($"{where} is '{resultType}', but the module has no Result definition to read it with.");
            return null;
        }
        FletEnumDefinition definition = _module.Enums[enumId];
        int ok = definition.Variants.ToList().FindIndex(variant => variant.Name == "Ok");
        int err = definition.Variants.ToList().FindIndex(variant => variant.Name == "Err");
        if (ok < 0 || err < 0)
        {
            Refuse($"{where} is '{resultType}', whose Result has no Ok and Err variants.");
            return null;
        }
        _sumUses.Add(CValueModel.VariantTableUse(enumId));

        CValueModel.SumLayout? layout = CValueModel.TryGetSumLayoutByCName(_module, internalType);
        if (layout is null && internalType != "FrogletValue")
        {
            Refuse($"{where} is '{resultType}', held as '{internalType}', which a library cannot read.");
            return null;
        }
        if (okType == FletTypeFacts.Void || okType == "Never")
        {
            Refuse($"{where} is '{resultType}': a Result needs an Ok type to return.");
            return null;
        }

        // The Ok payload as a value of its own: in a value struct it is a scalar or a literal String; boxed, it is
        // whatever the Ok type is held as on its own.
        string okInternal;
        int okRecord = -1;
        if (layout is not null)
        {
            CValueModel.SumField[] payload = layout.Variants[ok].Payload;
            if (!layout.Variants[ok].Present || payload.Length != 1)
            {
                Refuse($"{where} is '{resultType}', whose Ok carries no value a library can return.");
                return null;
            }
            okInternal = payload[0].CType;
        }
        else
        {
            IlValueType standalone = StandaloneType(okType);
            okRecord = CValueModel.TryGetByValueRecord(_module, standalone);
            okInternal = okRecord >= 0
                ? CValueModel.RecordValueName(okRecord)
                : CValueModel.TryGetCType(_module, standalone) ?? "";
        }
        if (!TryMap(okType, okInternal, okRecord, $"{where}: the Ok type of '{resultType}'", out Mapping? okMapping))
            return null;
        if (layout is null && okMapping!.Kind == Kind.Handle && okMapping.Sum is not null)
        {
            Refuse($"{where}: the Ok type of '{resultType}' is an enum with payloads inside a boxed Result, which a " +
                "library cannot return yet.");
            return null;
        }
        return new ResultShape(okMapping!, internalType, layout, enumId, ok, err);
    }

    /// <summary>The typed lowering's type for a value of <paramref name="name"/> held on its own.</summary>
    private static IlValueType StandaloneType(string name) =>
        name == "Bool"
            ? IlValueType.Boolean
            : FletTypeFacts.TryGetNumericType(name, out FletNumericType? numeric) && numeric is not null
                ? IlValueType.FromNumeric(numeric)
                : IlValueType.FromDynamic(name);

    private static bool IsScalar(string cType) => cType is "bool" or "double" or "float" or "int8_t" or "int16_t"
        or "int32_t" or "int64_t" or "uint8_t" or "uint16_t" or "uint32_t" or "uint64_t";

    private int IndexOfClass(string name)
    {
        for (int index = 0; index < _module.Classes.Count; index++)
        {
            if (string.Equals(_module.Classes[index].Name, name, StringComparison.Ordinal))
                return index;
        }
        return -1;
    }

    private void RegisterRecord(int recordId)
    {
        if (_records.Contains(recordId))
            return;
        // A record holding a record by value needs that one declared first.
        foreach (string fieldType in CValueModel.TryGetTypedFieldCTypes(_module, _module.Records[recordId]) ?? [])
        {
            if (CValueModel.InlineRecordOf(fieldType) is var inner and >= 0)
                RegisterRecord(inner);
        }
        _records.Add(recordId);
    }

    private void RegisterEnum(int enumId)
    {
        if (!_enums.Contains(enumId))
            _enums.Add(enumId);
    }

    private int RegisterHandle(string typeName, int classId)
    {
        int index = _handles.FindIndex(handle => handle.FrogletType == typeName);
        if (index >= 0)
            return index;
        string cName = $"{_name}_{CIdentifier(typeName)}";
        while (_handles.Any(handle => handle.CName == cName))
            cName += "_";
        _handles.Add(new HandleType(typeName, cName, classId));
        return _handles.Count - 1;
    }

    private string HandleCName(string typeName, int classId) => _handles[RegisterHandle(typeName, classId)].CName;

    private string RecordCName(int recordId) => $"{_name}_{CIdentifier(_module.Records[recordId].Name)}";

    private string EnumCName(int enumId) => $"{_name}_{CIdentifier(_module.Enums[enumId].Name)}";

    /// <summary>The handle types a parameter of <paramref name="type"/> accepts: its own, and its subclasses'.</summary>
    private int[] AcceptedHandles(Mapping type)
    {
        List<int> accepted = [type.HandleIndex];
        for (int index = 0; index < _handles.Count; index++)
        {
            HandleType handle = _handles[index];
            if (index != type.HandleIndex && handle.ClassId >= 0 &&
                _module.Classes[handle.ClassId].AssignableTypeNames.Contains(type.FrogletType, StringComparer.Ordinal))
                accepted.Add(index);
        }
        return [.. accepted];
    }

    /// <summary>A Froglet name or type as a C identifier: <c>List&lt;Int&gt;</c> is <c>List_Int</c>.</summary>
    internal static string CIdentifier(string text)
    {
        StringBuilder builder = new(text.Length);
        foreach (char character in text)
        {
            if (char.IsAsciiLetterOrDigit(character) || character == '_')
                builder.Append(character);
            else if (builder.Length > 0 && builder[^1] != '_')
                builder.Append('_');
        }
        string identifier = builder.ToString().TrimEnd('_');
        if (identifier.Length == 0 || char.IsAsciiDigit(identifier[0]))
            identifier = "_" + identifier;
        return FletCLibrary.CKeywords.Contains(identifier) ? identifier + "_" : identifier;
    }

    private static string UniqueName(string name, HashSet<string> taken)
    {
        while (!taken.Add(name))
            name += "_";
        return name;
    }

    /// <summary>
    /// Every public symbol, refusing two that collide: a Froglet function named like one of the runtime's own
    /// functions, or two names that become one C identifier.
    /// </summary>
    private void ReserveSymbols(List<Function> functions)
    {
        void Reserve(string symbol, string what)
        {
            if (_symbols.TryGetValue(symbol, out string? other))
            {
                _diagnostics.Add(new FletCFallbackReason("FLETC1516",
                    $"{what} would be the C symbol '{symbol}', which {other} already is. Rename one of them."));
                return;
            }
            _symbols[symbol] = what;
        }

        foreach (string own in (string[])["runtime_create", "runtime_destroy", "error_code", "error_message",
                     "string_free", "abi_version", "runtime_create_with", "memory_stats", "memory_configure", "memory_collect",
                     "memory_on_pressure", "memory_trim"])
            Reserve($"{_name}_{own}", "the library's own function");
        if (_usesDom)
        {
            foreach (string own in (string[])["dom_attach", "dom_dispatch", "dom_message", "dom_forget"])
                Reserve($"{_name}_{own}", "the library's page function");
        }
        foreach (HandleType handle in _handles)
        {
            Reserve($"{handle.CName}_retain", $"the retain of '{handle.FrogletType}' handles");
            Reserve($"{handle.CName}_release", $"the release of '{handle.FrogletType}' handles");
        }
        // An upcast is a static inline function of the header, not an exported symbol, but it is a C name all the same.
        foreach ((HandleType sub, HandleType @base) in Upcasts())
        {
            string upcast = UpcastName(sub, @base);
            _headerOnly.Add(upcast);
            Reserve(upcast, $"the upcast of '{sub.FrogletType}' handles to '{@base.FrogletType}'");
        }
        foreach (Function function in functions)
        {
            string what = function.Export.Description ?? $"the exported function '{function.Export.Name}'";
            if (function.Export.Symbol is not null)
                what += $" (its @symbol on line {function.Export.SymbolLine})";
            Reserve(function.Symbol, what);
        }
    }

    // ───────────────────────────── the header ─────────────────────────────

    private string ApiMacro => _macro + "_API";

    private string Status => _name + "_status";

    private string Runtime => _name + "_runtime";

    private string StringType => _name + "_string";

    private string RenderHeader(List<Function> functions)
    {
        StringBuilder h = new();
        string guard = _macro + "_H";
        h.Append("/*\n * ").Append(_name).Append(".h — the C interface of the Froglet library \"").Append(_name)
            .Append("\", generated by\n * frog build --lib from ").Append(FletCLibraryExports.ForComment(_sourceName))
            .Append(". Do not edit: rebuild the library instead.\n");
        if (_exports.ModuleDocumentation is { } moduleDocumentation)
        {
            h.Append(" *\n");
            foreach (string line in moduleDocumentation.Split('\n'))
                h.Append(" * ").AppendLine(FletCLibraryExports.ForComment(line).TrimEnd());
        }
        h.Append(" *\n * Every function returns its status, ").Append(Status).Append(": ").Append(_macro)
            .Append("_OK, or why it did not, with the details in\n * ").Append(_name).Append("_error_code() and ")
            .Append(_name).Append("_error_message(). Results come back through the last pointer, which\n")
            .Append(" * may be NULL to ignore them. The ABI is Docs/froglet/c-abi.md in the Froglet repository.\n */\n");
        h.Append("#ifndef ").AppendLine(guard).Append("#define ").AppendLine(guard).AppendLine();
        h.AppendLine("#include <stdbool.h>").AppendLine("#include <stddef.h>").AppendLine("#include <stdint.h>").AppendLine();
        // A caller's declarations carry no __declspec(dllimport): the library exports functions only, and a call to a
        // function reaches a DLL through its import library without it, while with it a caller linked to the static
        // library (or to the .c itself) fails on __imp_ symbols. One header serves both ways of linking.
        h.Append("/* Exported symbols: the DLL exports them; a caller links the DLL or the static library alike (")
            .Append(_macro).Append("_STATIC is accepted, and changes nothing). */\n");
        h.AppendLine("#if defined(_WIN32) || defined(__CYGWIN__)");
        h.Append("#  if defined(").Append(_macro).Append("_BUILD) && !defined(").Append(_macro).Append("_STATIC)\n#    define ")
            .Append(ApiMacro).AppendLine(" __declspec(dllexport)");
        h.Append("#  else\n#    define ").AppendLine(ApiMacro).AppendLine("#  endif");
        h.AppendLine("#elif defined(__GNUC__) || defined(__clang__)");
        h.Append("#  define ").Append(ApiMacro).AppendLine(" __attribute__((visibility(\"default\")))");
        h.Append("#else\n#  define ").AppendLine(ApiMacro).AppendLine("#endif").AppendLine();
        h.AppendLine("#ifdef __cplusplus").AppendLine("extern \"C\" {").AppendLine("#endif").AppendLine();

        h.Append("/* The ABI this header describes; ").Append(_name)
            .Append("_abi_version() returns the library's, which must match. */\n");
        h.Append("#define ").Append(_macro).Append("_ABI_VERSION ").Append(FletCLibrary.AbiVersion).AppendLine().AppendLine();

        h.AppendLine("/* How a call ended. */");
        h.Append("typedef int32_t ").Append(Status).AppendLine(";");
        h.AppendLine("enum {");
        h.Append("    /* The call succeeded; its result, if any, is in the last argument. */\n    ").Append(_macro).AppendLine("_OK = 0,");
        h.Append("    /* The function returned Result.Err: the error code is the Err's Error code, or \"\", and the\n")
            .Append("       message its text. */\n    ").Append(_macro).AppendLine("_ERR = 1,");
        h.Append("    /* The Froglet code failed: a throw, or a runtime error such as an overflow (FLET2003) or a\n")
            .Append("       division by zero (FLET2002). */\n    ").Append(_macro).AppendLine("_FAILED = 2,");
        h.Append("    /* The call broke the contract: a NULL pointer, a handle of another type or released, text that\n")
            .Append("       is not UTF-8, a second runtime. The code is ").Append(FletCLibrary.MisuseCode).Append(". */\n    ").Append(_macro)
            .AppendLine("_MISUSE = 3").AppendLine("};").AppendLine();

        h.Append("/*\n * The library's runtime: its globals and the last call's error. One exists at a time, and it is used\n")
            .Append(" * from one thread at a time.\n */\n");
        h.Append("typedef struct ").Append(Runtime).Append(' ').Append(Runtime).AppendLine(";").AppendLine();
        h.Append("/* A string the library made: UTF-8, `length` bytes, followed by a NUL. Free it with ").Append(_name)
            .Append("_string_free. */\n");
        h.Append("typedef struct ").Append(StringType).AppendLine(" {").AppendLine("    char *utf8;")
            .AppendLine("    size_t length;").Append("} ").Append(StringType).AppendLine(";").AppendLine();

        foreach (int recordId in _records)
            RenderRecordStruct(h, recordId);
        foreach (int enumId in _enums)
            RenderEnum(h, enumId);
        foreach (HandleType handle in _handles)
        {
            h.Append("/* A ").Append(FletCLibraryExports.ForComment(handle.FrogletType)).Append(", held by the caller. ");
            if (_exports.TypeDocumentation.TryGetValue(handle.FrogletType, out string? documentation))
                h.Append(FletCLibraryExports.ForComment(documentation.Replace('\n', ' '))).Append(' ');
            h.Append("Release it with ").Append(handle.CName).AppendLine("_release. */");
            h.Append("typedef struct ").Append(handle.CName).Append(' ').Append(handle.CName).AppendLine(";");
            h.Append(ApiMacro).Append(' ').Append(handle.CName).Append(" *").Append(handle.CName).Append("_retain(")
                .Append(handle.CName).AppendLine(" *handle);");
            h.Append(ApiMacro).Append(" void ").Append(handle.CName).Append("_release(").Append(handle.CName)
                .AppendLine(" *handle);").AppendLine();
        }
        // A subclass handle is accepted wherever its base class or interface is: in C, without a cast.
        foreach ((HandleType sub, HandleType @base) in Upcasts())
        {
            h.Append("/* A ").Append(FletCLibraryExports.ForComment(sub.FrogletType)).Append(" is a ")
                .Append(FletCLibraryExports.ForComment(@base.FrogletType))
                .AppendLine(": the same handle, no count taken. */");
            h.Append("static inline ").Append(@base.CName).Append(" *").Append(UpcastName(sub, @base)).Append('(')
                .Append(sub.CName).Append(" *handle) { return (").Append(@base.CName).AppendLine(" *)(void *)handle; }");
        }
        if (Upcasts().Any())
            h.AppendLine();

        h.AppendLine("/*");
        h.Append(" * Starts the library: runs its top-level code once. On success *runtime is the runtime; on failure it is\n")
            .Append(" * still set, unless memory ran out (then NULL), to a runtime that holds the error and refuses every\n")
            .Append(" * call: read the error, then destroy it.\n */\n");
        h.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_runtime_create(").Append(Runtime)
            .AppendLine(" **runtime);");
        h.Append("/* Releases the globals and every value a handle still holds; the handles are then only freed by their\n")
            .Append(" * release. NULL is ignored. */\n");
        h.Append(ApiMacro).Append(" void ").Append(_name).Append("_runtime_destroy(").Append(Runtime).AppendLine(" *runtime);");
        h.Append("/* The last call's error code (\"FLET2002\", a program's own, ...), \"\" after a success. */\n");
        h.Append(ApiMacro).Append(" const char *").Append(_name).Append("_error_code(const ").Append(Runtime)
            .AppendLine(" *runtime);");
        h.Append("/* The last call's error message, UTF-8, valid until the next call on this runtime. */\n");
        h.Append(ApiMacro).Append(" const char *").Append(_name).Append("_error_message(const ").Append(Runtime)
            .AppendLine(" *runtime);");
        h.Append("/* Frees a string the library returned, and empties it; NULL and an empty one are ignored. */\n");
        h.Append(ApiMacro).Append(" void ").Append(_name).Append("_string_free(").Append(StringType).AppendLine(" *string);");
        h.Append("/* The library's ABI version: ").Append(_macro).Append("_ABI_VERSION for a header that fits it. */\n");
        h.Append(ApiMacro).Append(" int32_t ").Append(_name).AppendLine("_abi_version(void);").AppendLine();
        RenderMemoryHeader(h);
        if (_usesDom)
            RenderDomHeader(h);

        foreach (Function function in functions)
        {
            h.AppendLine("/*");
            if (function.Export.Documentation is { } documentation)
            {
                foreach (string line in documentation.Split('\n'))
                    h.Append(" * ").AppendLine(FletCLibraryExports.ForComment(line).TrimEnd());
                h.AppendLine(" *");
            }
            h.Append(" * Froglet: ").AppendLine(FletCLibraryExports.ForComment(function.FrogletSignature));
            h.AppendLine(" */");
            h.Append(ApiMacro).Append(' ').Append(Prototype(function)).AppendLine(";").AppendLine();
        }

        if (_warnings.Count > 0)
        {
            h.AppendLine("/*");
            h.AppendLine(" * Exported but not in this library (FLETC1518):");
            foreach (FletCFallbackReason warning in _warnings)
                h.Append(" * - ").AppendLine(FletCLibraryExports.ForComment(warning.Message));
            h.AppendLine(" */").AppendLine();
        }

        h.AppendLine("#ifdef FROGLET_TRACK_ALLOCATIONS");
        h.Append("/* For tests: Froglet cells alive now (0 once the runtime is destroyed). Only in a library built with\n")
            .Append(" * -DFROGLET_TRACK_ALLOCATIONS. */\n");
        h.Append(ApiMacro).Append(" uint64_t ").Append(_name).AppendLine("_debug_live_cells(void);");
        h.AppendLine("#endif").AppendLine();
        h.AppendLine("#ifdef __cplusplus").AppendLine("}").AppendLine("#endif").AppendLine();
        h.Append("#endif /* ").Append(guard).AppendLine(" */");
        return h.ToString();
    }

    private void RenderRecordStruct(StringBuilder h, int recordId)
    {
        FletRecordDefinition record = _module.Records[recordId];
        string[] fieldTypes = CValueModel.TryGetTypedFieldCTypes(_module, record)!;
        h.Append("/* The record ").Append(FletCLibraryExports.ForComment(record.Name)).Append(", by value.");
        if (_exports.TypeDocumentation.TryGetValue(record.Name, out string? documentation))
            h.Append(' ').Append(FletCLibraryExports.ForComment(documentation.Replace('\n', ' ')));
        h.AppendLine(" */");
        h.Append("typedef struct ").Append(RecordCName(recordId)).AppendLine(" {");
        HashSet<string> taken = new(StringComparer.Ordinal);
        for (int field = 0; field < record.Fields.Count; field++)
        {
            h.Append("    ").Append(PublicFieldType(fieldTypes[field])).Append(' ')
                .Append(UniqueName(CIdentifier(record.Fields[field].Name), taken)).AppendLine(";");
        }
        h.Append("} ").Append(RecordCName(recordId)).AppendLine(";").AppendLine();
    }

    private string PublicFieldType(string internalType) =>
        CValueModel.InlineRecordOf(internalType) is var inner and >= 0 ? RecordCName(inner) : internalType;

    private void RenderEnum(StringBuilder h, int enumId)
    {
        FletEnumDefinition definition = _module.Enums[enumId];
        string cName = EnumCName(enumId);
        h.Append("/* The enum ").Append(FletCLibraryExports.ForComment(definition.Name)).Append(", as its variant's index.");
        if (_exports.TypeDocumentation.TryGetValue(definition.Name, out string? documentation))
            h.Append(' ').Append(FletCLibraryExports.ForComment(documentation.Replace('\n', ' ')));
        h.AppendLine(" */");
        h.Append("typedef int32_t ").Append(cName).AppendLine(";");
        h.AppendLine("enum {");
        HashSet<string> taken = new(StringComparer.Ordinal);
        for (int variant = 0; variant < definition.Variants.Count; variant++)
        {
            h.Append("    ").Append(UniqueName($"{cName}_{CIdentifier(definition.Variants[variant].Name)}", taken))
                .Append(" = ").Append(variant).AppendLine(variant + 1 < definition.Variants.Count ? "," : "");
        }
        h.AppendLine("};").AppendLine();
    }

    /// <summary>A function's C prototype: the runtime, its parameters, then the result's out pointer.</summary>
    private string Prototype(Function function)
    {
        List<string> parameters = [$"{Runtime} *runtime"];
        foreach (Parameter parameter in function.Parameters)
        {
            parameters.AddRange(parameter.Type.Kind switch
            {
                Kind.String => [$"const char *{parameter.CName}", $"size_t {parameter.CName}_length"],
                Kind.Handle => [$"{parameter.Type.PublicType} *{parameter.CName}"],
                _ => [$"{parameter.Type.PublicType} {parameter.CName}"]
            });
        }
        if ((function.Result?.Ok ?? function.Return) is { } returned)
        {
            parameters.Add(returned.Kind switch
            {
                Kind.String => $"{StringType} *result",
                Kind.Handle => $"{returned.PublicType} **result",
                _ => $"{returned.PublicType} *result"
            });
        }
        return $"{Status} {function.Symbol}({string.Join(", ", parameters)})";
    }

    // ───────────────────────────── the source ─────────────────────────────

    private string RenderSource(string unit, List<Function> functions)
    {
        StringBuilder c = new();
        c.Append("/*\n * ").Append(_name).Append(".c — the Froglet library \"").Append(_name)
            .Append("\", generated by frog build --lib from\n * ").Append(FletCLibraryExports.ForComment(_sourceName))
            .Append(". Do not edit: rebuild the library instead.\n *\n")
            .Append(" * One translation unit: the compiled module, CCMEL (the native runtime, private to this library) and\n")
            .Append(" * the functions ").Append(_name).Append(".h declares. Build it with any C11 compiler, -fvisibility=hidden\n")
            .Append(" * for a shared library; it needs libc and libm and nothing else.\n */\n");
        // Before any standard header: the runtime's getenv is deprecated under the MSVC headers (froglet-rt.h), and
        // the library's own header includes <stdint.h> first.
        c.AppendLine("#if defined(_WIN32) && !defined(_CRT_SECURE_NO_WARNINGS)").AppendLine("#define _CRT_SECURE_NO_WARNINGS").AppendLine("#endif");
        c.AppendLine("#define FROGLET_RT_PRIVATE 1");
        c.Append("#define ").Append(_macro).AppendLine("_BUILD 1");
        c.Append("#include \"").Append(_name).AppendLine(".h\"").AppendLine();
        // The runtime stays in its headers (FletCLibraryResult.SupportFiles): what a header defines and the unit
        // does not use is no warning there, where it would be in this file.
        c.AppendLine(unit);
        c.AppendLine("#include \"froglet-rt-lib.h\"").AppendLine();
        c.AppendLine("/* ───── The exported functions (FletCLibrary.cs). ───── */").AppendLine();
        c.Append("#define FLET_LIB_MAGIC 0x").Append(_magic.ToString("X8", CultureInfo.InvariantCulture)).AppendLine("u");
        c.Append("#define FLET_LIB_HANDLE_MAGIC 0x").Append(HandleMagic.ToString("X8", CultureInfo.InvariantCulture))
            .AppendLine("u").AppendLine();
        c.AppendLine("#define FLET_LIB_RUNTIME(runtime) ((FrogletLibRuntime *)(void *)(runtime))");
        // A page script's listeners and Json values go with its runtime; Json values also go at each call's start.
        c.Append("#define FLET_LIB_PAGE_RELEASE() do { ").Append(_usesDom ? "froglet_dom_release(); " : "")
            .Append(_usesJson ? "froglet_json_free(); " : "").AppendLine("} while (0)");
        c.Append("#define FLET_LIB_PAGE_ENTER() do { ").Append(_usesDom ? "froglet_dom_document_id = 0; " : "")
            .Append(_usesJson ? "froglet_json_reset(); " : "").AppendLine("} while (0)");
        c.AppendLine("#define FLET_LIB_HANDLE(handle) ((FrogletLibHandle *)(void *)(handle))");
        c.AppendLine("/* A wrapper's exit with an outcome: every path leaves through its one epilogue. */");
        c.AppendLine("#define FLET_LIB_RETURN(expression) do { outcome = (expression); goto flet_lib_done; } while (0)")
            .AppendLine();
        RenderLifecycle(c);
        if (_usesDom)
            RenderDomFunctions(c);
        foreach (HandleType handle in _handles)
            RenderHandleFunctions(c, handle);
        foreach (Function function in functions)
            RenderWrapper(c, function);
        c.AppendLine("#ifdef FROGLET_TRACK_ALLOCATIONS");
        c.Append(ApiMacro).Append(" uint64_t ").Append(_name).AppendLine("_debug_live_cells(void) {");
        c.AppendLine("    return froglet_live_cells;").AppendLine("}").AppendLine("#endif").AppendLine();
        c.AppendLine("/* ───── CCMEL's translation unit, private to this library. ───── */");
        c.AppendLine("#include \"froglet-rt.c\"");
        return c.ToString();
    }

    /// <summary>
    /// The memory part of the header: the runtime's world (Docs/froglet/memory.md) — its settings at creation, its
    /// counters, its collector and its pressure event. The two structs are froglet-rt-mem.h's own text, so the header
    /// and the runtime cannot disagree on their layout.
    /// </summary>
    private void RenderMemoryHeader(StringBuilder h)
    {
        h.AppendLine("/* ───── Memory: the runtime's world (Docs/froglet/memory.md). ───── */").AppendLine();
        h.AppendLine(MemoryTypesSource).AppendLine();
        h.Append("/* As ").Append(_name).Append("_runtime_create, with the world's settings: a quota, the collector's threshold, fuel\n")
            .Append(" * per call, a device profile... Fields at 0 fall back to the environment, then to the defaults. NULL: all. */\n");
        h.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_runtime_create_with(").Append(Runtime)
            .AppendLine(" **runtime, const FrogletWorldConfig *config);");
        h.Append("/* Reads the world's counters: bytes held, peak, blocks, refusals, collections, fuel. Set stats->size to\n")
            .Append(" * sizeof(FrogletMemoryStats) first. Cheap enough to call every frame. */\n");
        h.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_memory_stats(const ").Append(Runtime)
            .AppendLine(" *runtime, FrogletMemoryStats *stats);");
        h.Append("/* Changes settings of a live runtime: fields at 0 are kept, UINT64_MAX turns one off. */\n");
        h.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_memory_configure(").Append(Runtime)
            .AppendLine(" *runtime, const FrogletWorldConfig *config);");
        h.Append("/* Collects cycles for about budget_ns nanoseconds (0: all of them), for an idle moment or a frame's end.\n")
            .Append(" * Returns the candidates still waiting; UINT64_MAX for a runtime that is not this library's. */\n");
        h.Append(ApiMacro).Append(" uint64_t ").Append(_name).Append("_memory_collect(").Append(Runtime)
            .AppendLine(" *runtime, uint64_t budget_ns);");
        h.Append("/* Gives memory back, cheapest first, until max_bytes came back (0: all it can): the pool, the cycles, the\n")
            .Append(" * heap's free pages to the system. Returns the bytes the world holds less; UINT64_MAX for a runtime that is\n")
            .Append(" * not this library's. Between calls: a host's memory governor's releaser, or an idle moment. */\n");
        h.Append(ApiMacro).Append(" uint64_t ").Append(_name).Append("_memory_trim(").Append(Runtime)
            .AppendLine(" *runtime, uint64_t max_bytes);");
        h.Append("/* Called between calls once the world passed its pressure mark (80 % of the quota by default). */\n");
        h.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_memory_on_pressure(").Append(Runtime)
            .AppendLine(" *runtime, void (*handler)(void *context, uint64_t bytes, uint64_t quota), void *context);")
            .AppendLine();
    }

    /// <summary>The two structs of froglet-rt-mem.h, guarded by FROGLET_MEMORY_TYPES, as the header repeats them.</summary>
    private static string MemoryTypesSource { get; } = ExtractMemoryTypes();

    private static string ExtractMemoryTypes()
    {
        string source = FletCCompiler.RuntimeMemorySource;
        int start = source.IndexOf("#ifndef FROGLET_MEMORY_TYPES", StringComparison.Ordinal);
        int end = source.IndexOf("#endif", start, StringComparison.Ordinal);
        return source[start..(end + "#endif".Length)];
    }

    private void RenderMemoryFunctions(StringBuilder c)
    {
        c.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_runtime_create(")
            .Append(Runtime).AppendLine(" **runtime) {");
        c.Append("    return ").Append(_name).AppendLine("_runtime_create_with(runtime, NULL);").AppendLine("}");
        c.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_memory_stats(const ").Append(Runtime)
            .AppendLine(" *runtime, FrogletMemoryStats *stats) {");
        c.AppendLine("""
                const FrogletLibRuntime *state = (const FrogletLibRuntime *)(const void *)runtime;
                if (state == NULL || state->magic != FLET_LIB_MAGIC || state->world == NULL || stats == NULL)
                    return FROGLET_LIB_MISUSE;
                return froglet_world_stats(state->world, stats) ? FROGLET_LIB_OK : FROGLET_LIB_MISUSE;
            }
            """);
        c.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_memory_configure(").Append(Runtime)
            .AppendLine(" *runtime, const FrogletWorldConfig *config) {");
        c.AppendLine("""
                FrogletLibRuntime *state = FLET_LIB_RUNTIME(runtime);
                if (state == NULL || state->magic != FLET_LIB_MAGIC || state->world == NULL || config == NULL)
                    return FROGLET_LIB_MISUSE;
                froglet_world_configure(state->world, config);
                return FROGLET_LIB_OK;
            }
            """);
        c.Append(ApiMacro).Append(" uint64_t ").Append(_name).Append("_memory_collect(").Append(Runtime)
            .AppendLine(" *runtime, uint64_t budget_ns) {");
        c.AppendLine("""
                FrogletLibRuntime *state = FLET_LIB_RUNTIME(runtime);
                if (state == NULL || state->magic != FLET_LIB_MAGIC || state->world == NULL || state != froglet_lib_current)
                    return UINT64_MAX;
                FrogletWorld *previous = froglet_world_enter(state->world);
                uint64_t left;
                if (budget_ns == 0) {
                    froglet_gc_collect();
                    left = froglet_cycle_root_count;
                } else {
                    left = froglet_gc_step(budget_ns);
                }
                froglet_world_safe_point();
                froglet_world_enter(previous);
                return left;
            }
            """);
        c.Append(ApiMacro).Append(" uint64_t ").Append(_name).Append("_memory_trim(").Append(Runtime)
            .AppendLine(" *runtime, uint64_t max_bytes) {");
        c.AppendLine("""
                FrogletLibRuntime *state = FLET_LIB_RUNTIME(runtime);
                if (state == NULL || state->magic != FLET_LIB_MAGIC || state->world == NULL || state != froglet_lib_current)
                    return UINT64_MAX;
                return froglet_world_trim(state->world, max_bytes);
            }
            """);
        c.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_memory_on_pressure(").Append(Runtime)
            .AppendLine(" *runtime, void (*handler)(void *context, uint64_t bytes, uint64_t quota), void *context) {");
        c.AppendLine("""
                FrogletLibRuntime *state = FLET_LIB_RUNTIME(runtime);
                if (state == NULL || state->magic != FLET_LIB_MAGIC || state->world == NULL)
                    return FROGLET_LIB_MISUSE;
                froglet_world_set_pressure_handler(state->world, handler, context);
                return FROGLET_LIB_OK;
            }
            """);
    }

    private void RenderLifecycle(StringBuilder c)
    {
        string module = CTypeNames.FunctionName("$module", _module.Functions.Count);
        RenderMemoryFunctions(c);
        c.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_runtime_create_with(")
            .Append(Runtime).AppendLine(" **runtime, const FrogletWorldConfig *config) {");
        c.AppendLine("""
                if (runtime == NULL)
                    return FROGLET_LIB_MISUSE;
                *runtime = NULL;
                FrogletLibRuntime *created = froglet_lib_runtime_new(FLET_LIB_MAGIC);
                if (created == NULL)
                    return FROGLET_LIB_FAILED;
            """.TrimEnd());
        c.Append("    *runtime = (").Append(Runtime).AppendLine(" *)(void *)created;");
        c.AppendLine("""
                if (froglet_lib_current != NULL)
                    return froglet_lib_misuse(created, "A runtime of this library is alive already: destroy it first. "
                        "The library's globals are its runtime's, so there is one runtime at a time.");
                froglet_lib_current = created;
                /* The world opens once the runtime is this library's one: opening makes it the current world. */
                created->world = froglet_world_open(config);
                if (created->world == NULL)
                    return froglet_lib_fail_text(created, FROGLET_OUT_OF_MEMORY, "The runtime's world could not be opened.");
            #ifdef FROGLET_FUEL
                froglet_fuel_begin_tick();
            #endif
                FrogletStatus status = FROGLET_OK;
            """.TrimEnd());
        c.Append("    ").Append(module).AppendLine("(&status);");
        c.AppendLine("""
                if (status.code != NULL) {
                    int32_t failed = froglet_lib_failed(created, &status);
                    froglet_lib_leave();
                    return failed;
                }
                created->started = true;
                froglet_lib_leave();
                return FROGLET_LIB_OK;
            }
            """);
        c.Append(ApiMacro).Append(" void ").Append(_name).Append("_runtime_destroy(").Append(Runtime)
            .AppendLine(" *runtime) {");
        c.AppendLine("""
                FrogletLibRuntime *state = FLET_LIB_RUNTIME(runtime);
                if (state == NULL || state->magic != FLET_LIB_MAGIC)
                    return;
                if (state == froglet_lib_current) {
                    FLET_LIB_PAGE_RELEASE();
                    froglet_lib_runtime_free(state, flet_program_release);
                    return;
                }
                froglet_lib_clear(state);
                state->magic = FROGLET_LIB_DEAD;
                free(state);
            }
            """);
        c.Append(ApiMacro).Append(" const char *").Append(_name).Append("_error_code(const ").Append(Runtime)
            .AppendLine(" *runtime) {");
        c.AppendLine("""
                const FrogletLibRuntime *state = (const FrogletLibRuntime *)(const void *)runtime;
                return state != NULL && state->magic == FLET_LIB_MAGIC ? froglet_lib_code(state) : FROGLET_LIB_MISUSE_CODE;
            }
            """);
        c.Append(ApiMacro).Append(" const char *").Append(_name).Append("_error_message(const ").Append(Runtime)
            .AppendLine(" *runtime) {");
        c.AppendLine("""
                const FrogletLibRuntime *state = (const FrogletLibRuntime *)(const void *)runtime;
                if (state == NULL || state->magic != FLET_LIB_MAGIC)
                    return "The runtime is NULL, or not one this library created.";
                if (!state->started && state->code[0] == '\0')
                    return "The runtime did not start.";
                return froglet_lib_message(state);
            }
            """);
        c.Append(ApiMacro).Append(" void ").Append(_name).Append("_string_free(").Append(StringType).AppendLine(" *string) {");
        c.AppendLine("""
                if (string == NULL)
                    return;
                free(string->utf8);
                string->utf8 = NULL;
                string->length = 0;
            }
            """);
        c.Append(ApiMacro).Append(" int32_t ").Append(_name).AppendLine("_abi_version(void) {");
        c.Append("    return ").Append(FletCLibrary.AbiVersion).AppendLine(";").AppendLine("}").AppendLine();
    }

    /// <summary>A page script's part of the header: the host's table and the three entry points (c-abi.md, "Pages").</summary>
    private void RenderDomHeader(StringBuilder h)
    {
        h.AppendLine("""
            /*
             * A page script (std.dom). The host attaches a function for page calls. The document id is stable
             * within one export or listener invocation, so repeated reads can reuse it. `op` names the operation (Docs/froglet/dom.md lists them), `node` is the receiver's id,
             * `text` and `text2` the String arguments, `other` and `number` the others (a node's id, a listener's
             * index or an Int in `other`, then `number`; a Bool always in `number`, 0 or 1, -1 when left out). The host fills the result: `status` 0, or 1
             * when it refuses the call, 2 for a node it does not have, 3 past a bound, with the reason in `text`; else
             * `value` (an Int, a Bool, a node's id, 0 for none), `text` (has_text set; it stays the host's and must
             * live until the host is called again) or `nodes`.
             */
            #ifndef FROGLET_DOM_TYPES
            #define FROGLET_DOM_TYPES 1
            typedef struct FrogletDomCall {
                uint32_t op;
                uint32_t reserved;
                int64_t node;
                int64_t other;
                int64_t number;
                const char *text;
                size_t text_length;
                const char *text2;
                size_t text2_length;
            } FrogletDomCall;
            typedef struct FrogletDomResult {
                int32_t status;
                int32_t has_text;
                int64_t value;
                const char *text;
                size_t text_length;
                const int64_t *nodes;
                size_t node_count;
            } FrogletDomResult;
            typedef void (*FrogletDomHostFn)(void *context, const FrogletDomCall *call, FrogletDomResult *result);
            #endif
            """);
        h.Append("/* Gives the runtime its page: attach before calling start. A NULL host detaches it. */\n");
        h.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_dom_attach(").Append(Runtime)
            .AppendLine(" *runtime, FrogletDomHostFn host, void *context);");
        h.Append("/* Calls the listener (or timer callback) the host was handed, with the event's id (0 for a timer). */\n");
        h.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_dom_dispatch(").Append(Runtime)
            .AppendLine(" *runtime, int64_t listener, int64_t event);");
        h.Append("/* Calls the onMessage listener the host was handed with a message: channel and payload, UTF-8. */\n");
        h.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_dom_message(").Append(Runtime)
            .AppendLine(" *runtime, int64_t listener, const char *channel, size_t channel_length, const char *payload, size_t payload_length);");
        h.Append("/* Lets go a listener the host keeps no more (a timer that ran or was cleared, a listener removed), between two\n")
            .Append(" * calls: its function is released and its index may be handed again for another. */\n");
        h.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_dom_forget(").Append(Runtime)
            .AppendLine(" *runtime, int64_t listener);")
            .AppendLine();
    }

    private void RenderDomFunctions(StringBuilder c)
    {
        RenderDomFunction(c, "attach", ", FrogletDomHostFn host, void *context", """
                froglet_dom_document_id = 0;
                froglet_dom_host = host;
                froglet_dom_context = host != NULL ? context : NULL;
                froglet_lib_leave();
                return FROGLET_LIB_OK;
            }
            """);
        RenderDomFunction(c, "dispatch", ", int64_t listener, int64_t event", """
                FLET_LIB_PAGE_ENTER();
                FrogletStatus status = FROGLET_OK;
                if (!froglet_dom_listener_held(listener)) {
                    outcome = froglet_lib_misuse(state, "The listener is not one this runtime handed the host.");
                } else {
                    FrogletValue argument = froglet_dom_handle(event, 3);
                    froglet_dom_call_listener(listener, &argument, event != 0 ? 1 : 0, &status);
                    if (status.code != NULL)
                        outcome = froglet_lib_failed(state, &status);
                }
                froglet_lib_leave();
                return outcome;
            }
            """);
        RenderDomFunction(c, "forget", ", int64_t listener", """
                if (!froglet_dom_forget_listener(listener))
                    outcome = froglet_lib_misuse(state, "The listener is not one this runtime handed the host.");
                froglet_lib_leave();
                return outcome;
            }
            """);
        RenderDomFunction(c, "message",
            ", int64_t listener, const char *channel, size_t channel_length, const char *payload, size_t payload_length",
            """
                FLET_LIB_PAGE_ENTER();
                FrogletStatus status = FROGLET_OK;
                FrogletValue arguments[2] = { froglet_null(), froglet_null() };
                if (!froglet_dom_listener_held(listener)) {
                    outcome = froglet_lib_misuse(state, "The listener is not one this runtime handed the host.");
                    goto flet_lib_done;
                }
                switch (froglet_lib_text_from_utf8(channel, channel_length, &arguments[0], &status)) {
                case FROGLET_LIB_OK:
                    break;
                case FROGLET_LIB_MISUSE:
                    outcome = froglet_lib_misuse(state, "The channel is not UTF-8 (or is NULL with a length).");
                    goto flet_lib_done;
                default:
                    outcome = froglet_lib_failed(state, &status);
                    goto flet_lib_done;
                }
                switch (froglet_lib_text_from_utf8(payload, payload_length, &arguments[1], &status)) {
                case FROGLET_LIB_OK:
                    break;
                case FROGLET_LIB_MISUSE:
                    outcome = froglet_lib_misuse(state, "The payload is not UTF-8 (or is NULL with a length).");
                    goto flet_lib_done;
                default:
                    outcome = froglet_lib_failed(state, &status);
                    goto flet_lib_done;
                }
                froglet_dom_call_listener(listener, arguments, 2, &status);
                if (status.code != NULL)
                    outcome = froglet_lib_failed(state, &status);
                goto flet_lib_done;
            flet_lib_done:
                froglet_release(&arguments[0]);
                froglet_release(&arguments[1]);
                froglet_lib_leave();
                return outcome;
            }
            """);
    }

    /// <summary>
    /// One function of the page-script API: its signature, the entry every one of them makes into the runtime
    /// (a runtime that refuses the call answers its status at once), then <paramref name="body"/>.
    /// </summary>
    private void RenderDomFunction(StringBuilder c, string name, string parameters, string body)
    {
        c.Append(ApiMacro).Append(' ').Append(Status).Append(' ').Append(_name).Append("_dom_").Append(name).Append('(')
            .Append(Runtime).Append(" *runtime").Append(parameters).AppendLine(") {");
        c.AppendLine("""
                FrogletLibRuntime *state = FLET_LIB_RUNTIME(runtime);
                int32_t outcome = froglet_lib_enter(state, FLET_LIB_MAGIC);
                if (outcome != FROGLET_LIB_OK)
                    return outcome;
            """);
        c.AppendLine(body);
    }

    private void RenderHandleFunctions(StringBuilder c, HandleType handle)
    {
        c.Append(ApiMacro).Append(' ').Append(handle.CName).Append(" *").Append(handle.CName).Append("_retain(")
            .Append(handle.CName).AppendLine(" *handle) {");
        c.Append("    return (").Append(handle.CName)
            .AppendLine(" *)(void *)froglet_lib_handle_retain(FLET_LIB_HANDLE(handle), FLET_LIB_HANDLE_MAGIC);");
        c.AppendLine("}");
        c.Append(ApiMacro).Append(" void ").Append(handle.CName).Append("_release(").Append(handle.CName)
            .AppendLine(" *handle) {");
        c.AppendLine("    froglet_lib_handle_release(FLET_LIB_HANDLE(handle), FLET_LIB_HANDLE_MAGIC);");
        c.AppendLine("}").AppendLine();
    }

    /// <summary>
    /// One exported function: enter, convert and check every argument, call, convert the result, release what the
    /// call owned, leave. Every local is declared first, so each `goto` to the one exit skips no initialisation.
    /// </summary>
    private void RenderWrapper(StringBuilder c, Function function)
    {
        string callee = CTypeNames.FunctionName(_module.Functions[function.Id].Name, function.Id);
        Mapping? output = function.Result?.Ok ?? function.Return;
        StringBuilder declarations = new();
        StringBuilder body = new();
        StringBuilder releases = new();
        // One statement, so it can follow an `if` without braces.
        string Fail(string expression) => $"        FLET_LIB_RETURN({expression});\n";
        string Misuse(string message) => Fail($"froglet_lib_misuse(state, {CString(message)})");
        const string Failed = "froglet_lib_failed(state, &status)";
        string described = $"'{function.Export.Name}'";

        declarations.AppendLine("    FrogletLibRuntime *state = FLET_LIB_RUNTIME(runtime);");
        declarations.AppendLine("    int32_t outcome = froglet_lib_enter(state, FLET_LIB_MAGIC);");
        declarations.AppendLine("    FrogletStatus status = FROGLET_OK;");

        // The out pointer is cleared before anything can fail, so a failed call leaves nothing to free.
        if (output is not null)
        {
            body.Append("    if (result != NULL)\n        *result = ").Append(output.Kind switch
            {
                Kind.String => $"({StringType}){{ NULL, 0 }}",
                Kind.Handle => "NULL",
                Kind.Record => $"({output.PublicType}){{0}}",
                _ => $"({output.PublicType})0"
            }).AppendLine(";");
        }
        body.AppendLine("    if (outcome != FROGLET_LIB_OK)\n        return outcome;");
        body.AppendLine("    FLET_LIB_PAGE_ENTER();");

        List<string> arguments = [];
        for (int index = 0; index < function.Parameters.Length; index++)
        {
            Parameter parameter = function.Parameters[index];
            Mapping type = parameter.Type;
            string argument = $"flet_a{index}";
            string name = parameter.CName;
            string about = $"Parameter '{parameter.FrogletName}' of {described}";
            switch (type.Kind)
            {
                case Kind.Scalar:
                    arguments.Add(name);
                    break;
                case Kind.String:
                    declarations.Append("    FrogletValue ").Append(argument).AppendLine(" = froglet_null();");
                    body.Append("    switch (froglet_lib_text_from_utf8(").Append(name).Append(", ").Append(name)
                        .Append("_length, &").Append(argument).AppendLine(", &status)) {");
                    body.AppendLine("    case FROGLET_LIB_OK:\n        break;");
                    body.AppendLine("    case FROGLET_LIB_MISUSE:");
                    body.Append(Misuse($"{about} is not UTF-8 (or is NULL with a length)."));
                    body.AppendLine("    default:").Append(Fail(Failed)).AppendLine("    }");
                    releases.Append("    froglet_release(&").Append(argument).AppendLine(");");
                    arguments.Add(argument);
                    break;
                case Kind.Record:
                    declarations.Append("    ").Append(type.Internal).Append(' ').Append(argument).AppendLine(" = {0};");
                    body.Append("    ").Append(argument).Append(" = ").Append(ToInternalRecord(type.RecordId, name)).AppendLine(";");
                    arguments.Add(argument);
                    break;
                case Kind.Enum:
                    declarations.Append("    ").Append(type.Internal).Append(' ').Append(argument).AppendLine(" = {0};");
                    int count = _module.Enums[type.EnumId].Variants.Count;
                    body.Append("    if (").Append(name).Append(" < 0 || ").Append(name).Append(" >= ").Append(count).AppendLine(")");
                    body.Append(Misuse($"{about} is not a {type.FrogletType}: it is outside 0..{count - 1}."));
                    body.Append("    ").Append(argument).Append(".tag = (uint32_t)").Append(name).AppendLine(";");
                    arguments.Add(argument);
                    break;
                case Kind.Handle:
                    int[] accepted = AcceptedHandles(type);
                    declarations.Append("    ").Append(type.Sum is null ? "FrogletValue" : type.Internal).Append(' ')
                        .Append(argument).AppendLine(type.Sum is null ? " = froglet_null();" : " = {0};");
                    body.AppendLine("    {");
                    body.Append("        static const uint32_t flet_accepted[] = { ")
                        .Append(string.Join(", ", accepted.Select(value => value + "u"))).AppendLine(" };");
                    body.Append("        outcome = froglet_lib_handle_check(state, FLET_LIB_HANDLE(").Append(name)
                        .Append("), FLET_LIB_HANDLE_MAGIC, flet_accepted, ").Append(accepted.Length).Append(", ")
                        .Append(CString($"{about} is not a live {type.PublicType} handle of this runtime."))
                        .AppendLine(");");
                    body.AppendLine("        if (outcome != FROGLET_LIB_OK)\n            goto flet_lib_done;");
                    body.AppendLine("    }");
                    // Borrowed from the handle, which holds its count for the whole call.
                    if (type.Sum is null)
                    {
                        body.Append("    ").Append(argument).Append(" = FLET_LIB_HANDLE(").Append(name).AppendLine(")->value;");
                    }
                    else
                    {
                        body.Append("    ").Append(argument).Append(" = ").Append(type.Internal).Append("_unbox(FLET_LIB_HANDLE(")
                            .Append(name).AppendLine(")->value, &status);");
                        body.AppendLine("    if (status.code != NULL)").Append(Fail(Failed));
                    }
                    arguments.Add(argument);
                    break;
            }
        }

        string returned = function.Result?.Internal ?? function.Return?.Internal ?? "void";
        string call = $"{callee}({string.Join(", ", [.. arguments, "&status"])})";
        if (returned == "void")
        {
            body.Append("    ").Append(call).AppendLine(";");
        }
        else
        {
            declarations.Append("    ").Append(returned).Append(" flet_r = ").Append(ZeroOf(returned)).AppendLine(";");
            body.Append("    flet_r = ").Append(call).AppendLine(";");
            if (returned == "FrogletValue")
                releases.Append("    froglet_release(&flet_r);\n");
        }
        body.AppendLine("    if (status.code != NULL)").Append(Fail(Failed));

        if (function.Result is { } shape)
            RenderResult(body, declarations, shape, Fail, Failed);
        else if (function.Return is { } plain)
            RenderOutput(body, plain, "flet_r", owned: true, Fail, Failed);

        c.Append(ApiMacro).Append(' ').Append(Prototype(function)).AppendLine(" {");
        c.Append(declarations);
        c.Append(body);
        c.AppendLine("    goto flet_lib_done;");
        c.AppendLine("flet_lib_done:");
        c.Append(releases);
        c.AppendLine("    froglet_lib_leave();");
        c.AppendLine("    return outcome;");
        c.AppendLine("}").AppendLine();
    }

    /// <summary>
    /// The Ok value of a Result to the out pointer, or Err to <c>_ERR</c> with its message. A Result held as a value
    /// struct is read field by field; a boxed one through its variant table.
    /// </summary>
    private void RenderResult(StringBuilder body, StringBuilder declarations, ResultShape shape,
        Func<string, string> fail, string failed)
    {
        if (shape.Layout is { } layout)
        {
            CValueModel.SumVariant err = layout.Variants[shape.ErrVariant];
            if (err.Present)
            {
                body.Append("    if (flet_r.tag == ").Append(shape.ErrVariant).AppendLine("u)");
                string payload = err.Payload.Length == 0
                    ? "froglet_null()"
                    : BoxScalar(err.Payload[0].CType, $"flet_r.{err.Payload[0].Name}");
                body.Append(fail($"froglet_lib_error_value(state, FROGLET_LIB_ERR, \"\", {payload})"));
            }
            CValueModel.SumField ok = layout.Variants[shape.OkVariant].Payload[0];
            // A String in a value struct is a literal the struct borrows: read, never released.
            RenderOutput(body, shape.Ok, $"flet_r.{ok.Name}", owned: false, fail, failed);
            return;
        }

        string table = CValueModel.VariantTableName(shape.EnumId);
        int count = _module.Enums[shape.EnumId].Variants.Count;
        declarations.AppendLine("    FrogletValue flet_ok = froglet_null();");
        body.Append("    switch (froglet_variant_index(flet_r, ").Append(table).Append(", ").Append(count).AppendLine(")) {");
        body.Append("    case ").Append(shape.OkVariant).AppendLine(":\n        break;");
        body.Append("    case ").Append(shape.ErrVariant).AppendLine(":");
        body.Append(fail("froglet_lib_err(state, froglet_enum_has_payload(flet_r, 0) ? froglet_enum_payload(flet_r, 0) : froglet_null())"));
        body.AppendLine("    default:");
        body.Append(fail("froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, " +
            "\"The function returned a value that is not a Result.\")"));
        body.AppendLine("    }");
        body.AppendLine("    if (froglet_enum_has_payload(flet_r, 0))\n        flet_ok = froglet_enum_payload(flet_r, 0);");
        RenderBoxedOutput(body, declarations, shape.Ok, "flet_ok", fail, failed);
    }

    /// <summary>A value held as its compiled function's own C type to the out pointer.</summary>
    private void RenderOutput(StringBuilder body, Mapping type, string value, bool owned,
        Func<string, string> fail, string failed)
    {
        switch (type.Kind)
        {
            case Kind.Scalar:
                body.Append("    if (result != NULL)\n        *result = ").Append(value).AppendLine(";");
                break;
            case Kind.String:
                RenderText(body, value, fail);
                break;
            case Kind.Record:
                body.Append("    if (result != NULL)\n        *result = ").Append(ToPublicRecord(type.RecordId, value)).AppendLine(";");
                break;
            case Kind.Enum:
                body.Append("    if (result != NULL)\n        *result = (").Append(type.PublicType).Append(')')
                    .Append(value).AppendLine(".tag;");
                break;
            case Kind.Handle:
                body.AppendLine("    if (result != NULL) {");
                string held = value;
                if (type.Sum is not null)
                {
                    body.Append("        FrogletValue flet_boxed = ").Append(type.Internal).Append("_box(").Append(value)
                        .AppendLine(", &status);");
                    body.AppendLine("        if (status.code != NULL) {").Append(Indent(fail(failed))).AppendLine("        }");
                    held = "flet_boxed";
                }
                else if (!owned)
                {
                    held = $"froglet_retain({value})";
                }
                body.Append("        FrogletLibHandle *flet_handle = froglet_lib_handle_new(state, FLET_LIB_HANDLE_MAGIC, ")
                    .Append(type.HandleIndex).Append("u, ").Append(held).AppendLine(");");
                if (type.Sum is null && owned)
                    body.Append("        ").Append(value).AppendLine(" = froglet_null();");
                body.AppendLine("        if (flet_handle == NULL) {");
                body.Append(Indent(fail("froglet_lib_fail_text(state, FROGLET_OUT_OF_MEMORY, " +
                    "\"A handle could not be allocated.\")")));
                body.AppendLine("        }");
                body.Append("        *result = (").Append(type.PublicType).AppendLine(" *)(void *)flet_handle;");
                body.AppendLine("    }");
                break;
        }
    }

    /// <summary>A boxed value — a boxed Result's Ok payload, borrowed — to the out pointer.</summary>
    private void RenderBoxedOutput(StringBuilder body, StringBuilder declarations, Mapping type, string value,
        Func<string, string> fail, string failed)
    {
        switch (type.Kind)
        {
            case Kind.Scalar:
                // A Float payload may be an Integer the VM never widened; an exact width is range-checked.
                string number = $"({value}.kind == FROGLET_INTEGER ? (double)froglet_as_i64({value}) : froglet_unbox_f64({value}, &status))";
                string read = type.Internal switch
                {
                    "bool" => $"froglet_unbox_bool({value}, &status)",
                    "double" => number,
                    "float" => $"froglet_narrow_f32({number}, &status)",
                    "int64_t" => $"froglet_unbox_i64({value}, &status)",
                    _ => $"froglet_narrow_{CValueModel.ScalarSuffix(type.Internal)}(froglet_unbox_i64({value}, &status), &status)"
                };
                declarations.Append("    ").Append(type.Internal).AppendLine(" flet_value = 0;");
                body.Append("    flet_value = ").Append(read).AppendLine(";");
                body.AppendLine("    if (status.code != NULL)").Append(fail(failed));
                body.AppendLine("    if (result != NULL)\n        *result = flet_value;");
                break;
            case Kind.String:
                body.Append("    if (").Append(value).AppendLine(".kind != FROGLET_STRING)");
                body.Append(fail("froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, " +
                    "\"The function's Ok value is not a String.\")"));
                RenderText(body, value, fail);
                break;
            case Kind.Record:
                string definition = CValueModel.RecordDefinitionName(type.RecordId);
                body.Append("    if (").Append(value).Append(".kind != FROGLET_RECORD || froglet_as_record(").Append(value)
                    .Append(")->header.definition != &").Append(definition).AppendLine(")");
                body.Append(fail("froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, " +
                    "\"The function's Ok value is not the record it declares.\")"));
                string cell = $"(({CValueModel.RecordCellName(type.RecordId)} *)(void *)froglet_as_record({value}))";
                string fields = string.Join(", ", Enumerable.Range(0, _module.Records[type.RecordId].Fields.Count)
                    .Select(field => $".{CValueModel.RecordFieldName(field)} = {cell}->{CValueModel.RecordFieldName(field)}"));
                RenderOutput(body, type, $"(({type.Internal}){{ {fields} }})", owned: false, fail, failed);
                break;
            case Kind.Enum:
                string table = CValueModel.VariantTableName(type.EnumId);
                int count = _module.Enums[type.EnumId].Variants.Count;
                body.Append("    if (froglet_variant_index(").Append(value).Append(", ").Append(table).Append(", ")
                    .Append(count).AppendLine(") < 0)");
                body.Append(fail("froglet_lib_fail_text(state, FROGLET_KIND_MISMATCH, " +
                    "\"The function's Ok value is not the enum it declares.\")"));
                body.Append("    if (result != NULL)\n        *result = (").Append(type.PublicType).Append(")froglet_variant_index(")
                    .Append(value).Append(", ").Append(table).Append(", ").Append(count).AppendLine(");");
                break;
            case Kind.Handle:
                RenderOutput(body, type, value, owned: false, fail, failed);
                break;
        }
    }

    private static void RenderText(StringBuilder body, string value, Func<string, string> fail)
    {
        body.AppendLine("    if (result != NULL) {");
        body.AppendLine("        size_t flet_length = 0;");
        body.Append("        char *flet_utf8 = froglet_lib_text_to_utf8(").Append(value).AppendLine(", &flet_length);");
        body.AppendLine("        if (flet_utf8 == NULL) {");
        body.Append(Indent(fail("froglet_lib_fail_text(state, FROGLET_OUT_OF_MEMORY, " +
            "\"The result could not be encoded as UTF-8.\")")));
        body.AppendLine("        }");
        body.AppendLine("        result->utf8 = flet_utf8;");
        body.AppendLine("        result->length = flet_length;");
        body.AppendLine("    }");
    }

    private static string Indent(string text) =>
        string.Concat(text.Split('\n').Select(line => line.Length == 0 ? "" : "    " + line + "\n"));

    private static string BoxScalar(string cType, string expression) => cType switch
    {
        CValueModel.TextFieldCType => expression,
        "bool" => $"froglet_from_bool({expression})",
        "double" => $"froglet_from_f64({expression})",
        "float" => $"froglet_from_f64((double)({expression}))",
        _ => $"froglet_from_i64((int64_t)({expression}))"
    };

    private static string ZeroOf(string cType) => cType switch
    {
        "FrogletValue" => "froglet_null()",
        _ when IsScalar(cType) => "0",
        _ => "{0}"
    };

    /// <summary>The public struct of a record as the compiled code's value struct, field by field.</summary>
    private string ToInternalRecord(int recordId, string value)
    {
        FletRecordDefinition record = _module.Records[recordId];
        string[] types = CValueModel.TryGetTypedFieldCTypes(_module, record)!;
        HashSet<string> taken = new(StringComparer.Ordinal);
        List<string> fields = [];
        for (int field = 0; field < types.Length; field++)
        {
            string member = $"{value}.{UniqueName(CIdentifier(record.Fields[field].Name), taken)}";
            string converted = CValueModel.InlineRecordOf(types[field]) is var inner and >= 0
                ? ToInternalRecord(inner, member)
                : member;
            fields.Add($".{CValueModel.RecordFieldName(field)} = {converted}");
        }
        return $"({CValueModel.RecordValueName(recordId)}){{ {string.Join(", ", fields)} }}";
    }

    /// <summary>A value struct as the record's public struct, field by field.</summary>
    private string ToPublicRecord(int recordId, string value)
    {
        FletRecordDefinition record = _module.Records[recordId];
        string[] types = CValueModel.TryGetTypedFieldCTypes(_module, record)!;
        HashSet<string> taken = new(StringComparer.Ordinal);
        List<string> fields = [];
        for (int field = 0; field < types.Length; field++)
        {
            string member = $"{value}.{CValueModel.RecordFieldName(field)}";
            string converted = CValueModel.InlineRecordOf(types[field]) is var inner and >= 0
                ? ToPublicRecord(inner, member)
                : member;
            fields.Add($".{UniqueName(CIdentifier(record.Fields[field].Name), taken)} = {converted}");
        }
        return $"({RecordCName(recordId)}){{ {string.Join(", ", fields)} }}";
    }

    /// <summary>A C string literal; everything outside printable ASCII as an octal escape of its UTF-8.</summary>
    private static string CString(string text)
    {
        StringBuilder builder = new("\"");
        foreach (byte value in Encoding.UTF8.GetBytes(text))
        {
            if (value is (byte)'"' or (byte)'\\' or (byte)'?')
                builder.Append('\\').Append((char)value);
            else if (value is >= 0x20 and < 0x7F)
                builder.Append((char)value);
            else
                builder.Append('\\').Append(Convert.ToString(value, 8).PadLeft(3, '0'));
        }
        return builder.Append('"').ToString();
    }
}

/// <summary>What <see cref="FletCCompiler.CompileLibrary"/> is asked to compile, and what it reports back.</summary>
internal sealed class CLibraryUnit(IReadOnlySet<int> exported)
{
    /// <summary>The exported functions, by id.</summary>
    internal IReadOnlySet<int> Exported { get; } = exported;

    /// <summary>How each exported function is called, filled in as the unit is emitted.</summary>
    internal Dictionary<int, CFunctionSignature> Signatures { get; } = [];

    /// <summary>Sum types the wrappers read beyond those the unit uses itself: variant tables of boxed enums.</summary>
    internal HashSet<string> SumUses { get; } = new(StringComparer.Ordinal);
}
