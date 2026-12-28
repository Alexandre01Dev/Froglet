using Froglet.Bytecode;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// <c>extern "library" fun name(parameters): Return</c> — functions implemented by a native library and called
/// through the C ABI.
/// </summary>
/// <remarks>
/// <para>
/// An extern compiles to an ordinary Froglet function whose whole body is one <see cref="OpCode.CallExtern"/>
/// and a return. Every caller therefore uses an ordinary <see cref="OpCode.CallFlet"/>: named arguments,
/// defaults, arity, the static argument checks and the runtime parameter contracts are the ones every function
/// has, and the extern can be passed around as a function value. Each backend implements exactly one new
/// thing, the C call itself, and it does so knowing its arguments already satisfy their declared types.
/// </para>
/// <para>
/// Native code is opt-in twice. The host has to allow it (<c>FletHostBuilder.AllowNativeLibraries</c>), because
/// the host is the process the library is loaded into; and a project governed by <c>project.pad</c> has to
/// list each library with <c>native &lt;name&gt;</c>. A library package lists the libraries its own externs bind in
/// its own manifest, and the project consents by granting it the <c>ffi</c> capability (<c>frog.lock</c>), so a
/// dependency cannot start loading native code without the project saying so.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private readonly List<FletExternFunction> _externs = [];

    private void DeclareExternFunction(FunctionDeclarationSyntax function, bool isExported = false, bool refused = false)
    {
        string name = function.Identifier.Text;
        if (function.HasBody)
        {
            Report("FLET1854",
                $"Extern function '{name}' cannot have a body: its implementation is the native symbol.",
                function.Body!.Span);
        }

        ValidateParameters(function.Parameters);
        ValidateParameterDefaults(function.Parameters, allowDefaults: true);
        ValidateTypeReference(function.ReturnType);

        int externId = !refused && TryCreateExtern(function, out FletExternFunction? declaration)
            ? AddExtern(declaration!, function)
            : -1;

        FunctionBuilder builder = new(
            _functionBuilders.Count,
            name,
            function.Parameters,
            SyntheticExternBody(function),
            _currentModule,
            function.ReturnType)
        {
            ExternId = externId,
            IsExtern = true,
            IsExported = isExported,
            DeclarationSpan = function.Identifier.Span
        };
        // Externs may form an overload set too, each over its own C symbol.
        if (!TryJoinFunctionOverloads(function, builder))
            return;
        _functionBuilders.Add(builder);
    }

    private bool TryCreateExtern(FunctionDeclarationSyntax function, out FletExternFunction? declaration)
    {
        declaration = null;
        string name = function.Identifier.Text;
        TextSpan headerSpan = function.ExternHeaderSpan;
        bool valid = true;

        string? library = function.ExternLibraryName;
        if (string.IsNullOrWhiteSpace(library) || library.Contains('\0'))
        {
            Report("FLET1853", $"Extern function '{name}' needs a library name, for example extern \"m\".",
                function.ExternLibrary?.Span ?? headerSpan);
            valid = false;
            library = null;
        }

        // extern "kotlin:com.example.Haptics" or "swift:Haptics" (FROGLET_SPEC.md §15.4.15): the glue Froglet generates
        // is the C function called; no library to load, no 'native' line, and only the types the glue carries.
        bool foreign = Foreign.FletForeignLanguages.TryParse(library, out string foreignLanguage, out string foreignOwner);
        if (foreign && !Foreign.FletForeignLanguages.IsValidOwner(foreignLanguage, foreignOwner))
        {
            Report("FLET1853",
                foreignLanguage switch
                {
                    Foreign.FletForeignLanguages.Kotlin =>
                        $"'{foreignOwner}' is not a class name: extern \"kotlin:com.example.Haptics\" names the class whose " +
                        "static method is called.",
                    Foreign.FletForeignLanguages.Java =>
                        $"'{foreignOwner}' is not a class name: extern \"java:java.lang.Math\" names the class whose " +
                        "static method is called.",
                    _ => $"'{foreignOwner}' is not a type name: extern \"swift:Haptics\" names the type whose static " +
                         "function is called.",
                },
                function.ExternLibrary!.Span);
            valid = false;
        }
        if (foreign && SelectedPlatform is { } selected &&
            !Foreign.FletForeignLanguages.PlatformsOf(foreignLanguage).Contains(selected))
        {
            Report("FLET1859",
                $"A {Foreign.FletForeignLanguages.DisplayName(foreignLanguage)} function exists only in " +
                $"the program of {Foreign.FletForeignLanguages.PlatformsOf(foreignLanguage)}: put " +
                $"'{Foreign.FletForeignLanguages.PlacementAnnotation(foreignLanguage)}' " +
                $"before '{name}', or declare it in a " +
                (foreignLanguage == Foreign.FletForeignLanguages.Java ? "file headed 'target jvm'." : "per-platform file."),
                headerSpan);
            valid = false;
        }

        // A foreign extern's 'as' names the Kotlin or Swift function (extern "kotlin:a.B" fun tap(): Bool as "vibrate");
        // its C symbol is always the glue's.
        // A Java extern's 'as' may add the method's JVM descriptor: as "abs(I)I" calls Math.abs(int) with an Int.
        string foreignMethod = function.ExternSymbolName ?? name;
        string? javaDescriptor = null;
        if (foreign && foreignLanguage == Foreign.FletForeignLanguages.Java && foreignMethod.IndexOf('(') is var paren and > 0)
        {
            javaDescriptor = foreignMethod[paren..];
            foreignMethod = foreignMethod[..paren];
        }
        string symbol = foreign
            ? Foreign.FletForeignLanguages.GlueSymbol(foreignLanguage, foreignOwner, foreignMethod)
            : function.ExternSymbolName ?? name;
        if (!IsCIdentifier(symbol))
        {
            Report("FLET1853",
                $"'{symbol}' is not a C symbol name; an extern binds to an identifier of letters, digits and " +
                "underscores.",
                function.ExternSymbol?.Span ?? function.Identifier.Span);
            valid = false;
        }

        if (_host.NativeLibraries is null && !foreign)
        {
            Report("FLET1850",
                $"Extern function '{name}' calls native code, which this host does not allow. A host enables " +
                "native libraries with FletHostBuilder.AllowNativeLibraries().",
                headerSpan);
            valid = false;
        }

        // A package names the libraries its own externs bind, in its own manifest; the project consents by granting
        // it the ffi capability (frog.lock, checked with the other capabilities). The project's own code is
        // authorized by the project's manifest.
        FletProjectManifest? governing = _currentModule.Source.Package?.Manifest ?? _sourceGraph.ProjectSettings.Manifest;
        if (library is not null && governing is not null && !foreign &&
            !governing.NativeLibraries.Contains(library, StringComparer.Ordinal) &&
            !InteropBridgeBinds(governing, library))
        {
            Report("FLET1851",
                _currentModule.Source.Package is { } package
                    ? $"Package '{package.Name}' binds native library '{library}' without declaring it; its " +
                      $"{Path.GetFileName(governing.FilePath)} needs the line 'native {library}'."
                    : $"Native library '{library}' is not authorized by {Path.GetFileName(governing.FilePath)}; " +
                      $"add the line 'native {library}' to allow it.",
                function.ExternLibrary?.Span ?? headerSpan);
            valid = false;
        }

        List<FletExternType> parameters = [];
        foreach (ParameterSyntax parameter in function.Parameters)
        {
            string? typeName = parameter.Type?.Name;
            TextSpan typeSpan = parameter.Type?.Span ?? parameter.Span;
            if (TryResolveExternRecord(typeName, typeSpan, out FletExternType record, out bool recordRefused))
            {
                if (parameter.IsReference)
                {
                    Report("FLET1855",
                        $"Extern parameter '{parameter.Identifier.Text}' cannot be a ref to the record " +
                        $"'{typeName}': a record crosses the C ABI by value, and a struct by pointer is not " +
                        "supported yet.",
                        parameter.Span);
                    valid = false;
                    continue;
                }
                if (parameter.CountType is not null)
                {
                    ReportMisplacedCount(parameter);
                    valid = false;
                    continue;
                }
                parameters.Add(record);
                continue;
            }
            if (recordRefused)
            {
                valid = false;
                continue;
            }
            if (!FletExternType.TryFromFletTypeName(typeName, allowVoid: false, out FletExternType type))
            {
                Report("FLET1852",
                    $"Extern parameter '{parameter.Identifier.Text}' has type '{typeName ?? FletTypeFacts.Any}', " +
                    "which has no C representation; declare Bool, an Int or Float type, String, Pointer, or a " +
                    "List of a number type or Bool.",
                    typeSpan);
                valid = false;
                continue;
            }
            if (type.IsList && !FletExternCalls.IsListElementSupported(type.Scalar))
            {
                Report("FLET1852",
                    $"Extern parameter '{parameter.Identifier.Text}' is a '{typeName}'; a list crosses the C ABI " +
                    "as a pointer to its own storage, which exists for a List of Bool or of a number type.",
                    typeSpan);
                valid = false;
                continue;
            }
            if (parameter.IsReference)
            {
                // A ref is one C pointer to the argument's storage: a scalar or a Pointer through a temporary
                // copied back, a list's elements without their count. A string has an owner a pointer to it
                // cannot name, so `char **` out-parameters are not one of them.
                if (type.Scalar == FletExternScalar.String)
                {
                    Report("FLET1855",
                        $"Extern parameter '{parameter.Identifier.Text}' cannot be a ref String: a string written " +
                        "back through 'char **' has an owner the declaration cannot name. Return the string " +
                        "instead, or receive it as a Pointer.",
                        parameter.Span);
                    valid = false;
                    continue;
                }
                type = type.AsReference();
            }
            if (parameter.CountType is { } countType)
            {
                if (!type.IsList || type.IsReference)
                {
                    ReportMisplacedCount(parameter);
                    valid = false;
                    continue;
                }
                if (!TryResolveExternCount(countType, out FletExternScalar countScalar, out string countCName))
                {
                    Report("FLET1852",
                        $"The count of extern parameter '{parameter.Identifier.Text}' has type '{countType.Name}'; " +
                        "a count is an integer type, such as UInt32, Int32, CULong or CLong, as the C header " +
                        "declares it.",
                        countType.Span);
                    valid = false;
                    continue;
                }
                type = type.WithCount(countScalar, countCName);
            }
            parameters.Add(type);
        }

        FletExternType returnType = new(FletExternScalar.Void);
        bool returnIsRecord = false;
        bool returnRefused = false;
        if (function.ReturnType is not null)
        {
            returnIsRecord = TryResolveExternRecord(function.ReturnType.Name, function.ReturnType.Span,
                out FletExternType returned, out returnRefused);
            if (returnIsRecord)
                returnType = returned;
            else if (returnRefused)
                valid = false;
        }
        if (function.ReturnType is not null && !returnIsRecord && !returnRefused &&
            (!FletExternType.TryFromFletTypeName(function.ReturnType.Name, allowVoid: true, out returnType) ||
             returnType.IsList))
        {
            Report("FLET1852",
                $"Extern function '{name}' returns '{function.ReturnType.Name}', which has no C representation; " +
                "declare Void, Bool, an Int or Float type, String, Pointer, or a record of number fields.",
                function.ReturnType.Span);
            valid = false;
        }

        if (foreign)
        {
            for (int index = 0; index < parameters.Count && index < function.Parameters.Count; index++)
            {
                if (!Foreign.FletForeignLanguages.Crosses(parameters[index], asResult: false))
                {
                    Report("FLET1858",
                        $"Parameter '{function.Parameters[index].Identifier.Text}' cannot cross to " +
                        $"{Foreign.FletForeignLanguages.DisplayName(foreignLanguage)}: the generated glue " +
                        "carries Bool, Int32, Int64 (Int), Float32, Float64 (Float) and String, by value.",
                        function.Parameters[index].Span);
                    valid = false;
                }
            }
            if (!Foreign.FletForeignLanguages.Crosses(returnType, asResult: true))
            {
                Report("FLET1858",
                    $"'{name}' cannot return '{function.ReturnType?.Name}' from " +
                    $"{Foreign.FletForeignLanguages.DisplayName(foreignLanguage)}: the generated glue " +
                    "returns Void, Bool, Int32, Int64 (Int), Float32, Float64 (Float) or String.",
                    function.ReturnType?.Span ?? function.Identifier.Span);
                valid = false;
            }
            if (function.ExternFreeSymbol is not null)
            {
                Report("FLET1858",
                    $"A {Foreign.FletForeignLanguages.DisplayName(foreignLanguage)} function's string is released by " +
                    "the generated glue: drop the 'free' clause.",
                    function.ExternFreeKeyword!.Span);
                valid = false;
            }
        }

        // A Java method's String is a java.lang.String on the JVM: nothing to release.
        string? freeSymbol = foreign && foreignLanguage != Foreign.FletForeignLanguages.Java &&
                             returnType.Scalar == FletExternScalar.String && !returnType.IsList &&
                             !returnType.IsRecord
            ? Foreign.FletForeignBindings.FreeSymbol
            : function.ExternFreeSymbolName;
        if (function.ExternFreeSymbol is not null && !foreign)
        {
            if (returnType.Scalar != FletExternScalar.String || returnType.IsList || returnType.IsRecord)
            {
                Report("FLET1857",
                    $"Extern function '{name}' names a release function with 'free', which only a String result " +
                    "takes: the string is copied and the library's pointer released at once. A Pointer is " +
                    "released by calling the library's own function when the program is done with it.",
                    function.ExternFreeKeyword!.Span);
                valid = false;
            }
            if (freeSymbol is null || !IsCIdentifier(freeSymbol))
            {
                Report("FLET1853",
                    $"'{freeSymbol}' is not a C symbol name; 'free' names a function of letters, digits and " +
                    "underscores.",
                    function.ExternFreeSymbol.Span);
                valid = false;
            }
        }

        if (javaDescriptor is not null &&
            Foreign.FletForeignLanguages.CheckJavaDescriptor(javaDescriptor, parameters, returnType) is { } descriptorProblem)
        {
            Report("FLET1853", $"'{foreignMethod}{javaDescriptor}': {descriptorProblem}", function.ExternSymbol?.Span ?? headerSpan);
            valid = false;
        }

        if (!valid)
            return false;

        // Java overloads are one name with several descriptors: each its own symbol, so they form an overload set.
        if (foreign && foreignLanguage == Foreign.FletForeignLanguages.Java)
        {
            symbol += "_" + Foreign.FletForeignLanguages.MangleDescriptor(
                javaDescriptor ?? Foreign.FletForeignLanguages.JavaDescriptor(parameters, returnType));
        }

        declaration = new FletExternFunction(
            name,
            library!,
            symbol,
            parameters.ToArray(),
            returnType,
            _currentModule.Source.SourceIndex,
            MapGlueSpan(function.Span),
            freeSymbol)
        {
            ForeignLanguage = foreign ? foreignLanguage : null,
            ForeignOwner = foreign ? foreignOwner : null,
            ForeignMethod = foreign ? foreignMethod : null,
            ForeignDescriptor = javaDescriptor,
            ParameterNames = function.Parameters.Select(parameter => parameter.Identifier.Text).ToArray()
        };
        return true;
    }

    /// <summary>
    /// A record crossing by value: a C struct of its fields, which exists when every field is a Bool or a
    /// number type of any width — each a C scalar of that width, as every backend lays the struct out. The field
    /// types are read from the record's declaration, so an extern may be written before the record it uses.
    /// </summary>
    /// <returns>Whether <paramref name="typeName"/> named a record that crosses by value.</returns>
    private bool TryResolveExternRecord(string? typeName, TextSpan span, out FletExternType type, out bool refused)
    {
        type = default;
        refused = false;
        if (typeName is null || !TryResolveRecord(typeName, out RecordBuilder? record) || record is null)
            return false;

        List<FletExternScalar> fields = [];
        foreach (RecordFieldSyntax field in record.Declaration.Fields)
        {
            if (!FletExternType.TryFromFletTypeName(field.Type.Name, allowVoid: false, out FletExternType fieldType) ||
                fieldType.IsList || !FletExternCalls.IsListElementSupported(fieldType.Scalar))
            {
                Report("FLET1852",
                    $"Record '{record.Name}' cannot cross the C ABI: its field '{field.Identifier.Text}' is " +
                    $"'{field.Type.Name}', and a record passes as a C struct only when every field is a Bool or " +
                    "a number type, such as Int32, UInt8 or Float32.",
                    span);
                refused = true;
                return false;
            }
            fields.Add(fieldType.Scalar);
        }

        if (fields.Count == 0)
        {
            Report("FLET1852", $"Record '{record.Name}' has no fields, and C has no empty struct.", span);
            refused = true;
            return false;
        }

        type = FletExternType.Record(record.Id, record.Name, fields);
        return true;
    }

    private int AddExtern(FletExternFunction declaration, FunctionDeclarationSyntax function)
    {
        // A C symbol is one function wherever it is declared: two declarations disagreeing on its signature
        // would make the backends disagree on the program, and the C one refuse to compile it.
        FletExternFunction? conflict = _externs.FirstOrDefault(existing =>
            string.Equals(existing.Symbol, declaration.Symbol, StringComparison.Ordinal) &&
            !existing.HasSameSignature(declaration));
        if (conflict is not null)
        {
            Report("FLET1856",
                $"Extern function '{declaration.Name}' declares symbol '{declaration.Symbol}' as " +
                $"'{declaration.CPrototype}', but '{conflict.Name}' already declares it as '{conflict.CPrototype}'.",
                function.Identifier.Span);
            return -1;
        }

        // The release function is a C symbol too: `void release(void *)`, which an extern declaring it must agree with.
        foreach (FletExternFunction existing in _externs)
        {
            FletExternFunction? conflicting =
                FreeSymbolConflicts(declaration, existing) ?? FreeSymbolConflicts(existing, declaration);
            if (conflicting is not null)
            {
                Report("FLET1856",
                    $"Symbol '{conflicting.Symbol}' is declared as '{conflicting.CPrototype}', but a 'free' clause " +
                    $"releases strings with it, which needs 'void {conflicting.Symbol}(void *)': declare it " +
                    "taking one Pointer (or Pointer?) and returning Void.",
                    function.Identifier.Span);
                return -1;
            }
        }

        _externs.Add(declaration);
        return _externs.Count - 1;
    }

    /// <summary>
    /// The extern among the two that binds the other's release function with a signature other than
    /// <c>void (void *)</c>, or null when they agree.
    /// </summary>
    private static FletExternFunction? FreeSymbolConflicts(FletExternFunction releasing, FletExternFunction other)
    {
        if (releasing.FreeSymbol is null ||
            !string.Equals(releasing.FreeSymbol, other.Symbol, StringComparison.Ordinal))
            return null;
        bool releases = other.ReturnType.Scalar == FletExternScalar.Void && !other.ReturnType.IsRecord &&
            other.Parameters.Count == 1 && other.Parameters[0] is
            { Scalar: FletExternScalar.Pointer, IsList: false, IsReference: false, IsRecord: false };
        return releases ? null : other;
    }

    /// <summary>
    /// The body of the function an extern compiles to: its parameters, the native call, and the result.
    /// </summary>
    private void CompileExternBody(FunctionBuilder function)
    {
        // Glue's raw extern fails at the declaration the glue was written for (FletExternGlueSynthesis).
        TextSpan span = MapGlueSpan(function.Body.CloseBraceToken.Span);
        if (function.ExternId < 0)
        {
            // Already reported; the module is not produced, but the function still needs a well-formed body.
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
            Emit(OpCode.Return, span);
            return;
        }

        for (int index = 0; index < function.Parameters.Count; index++)
            Emit(OpCode.LoadLocal, index, span);
        _instructions.Add(new Instruction(
            OpCode.CallExtern,
            function.ExternId,
            function.Parameters.Count,
            span,
            _currentModule.Source.SourceIndex));
        Emit(OpCode.Return, span);
    }

    /// <summary>
    /// An empty block standing in for the body an extern does not have, positioned at the end of its
    /// declaration so a runtime error inside the call points at the declaration.
    /// </summary>
    private static BlockStatementSyntax SyntheticExternBody(FunctionDeclarationSyntax function)
    {
        int position = function.Span.End;
        return new BlockStatementSyntax(
            new SyntaxToken(SyntaxKind.OpenBraceToken, position, string.Empty, null),
            Array.Empty<StatementSyntax>(),
            new SyntaxToken(SyntaxKind.CloseBraceToken, position, string.Empty, null));
    }

    private static bool IsCIdentifier(string value) =>
        value.Length > 0 &&
        (char.IsAsciiLetter(value[0]) || value[0] == '_') &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    /// <summary>
    /// <c>count</c> belongs to a list passed with its element count; anything else — a scalar, a record, a
    /// <c>ref</c> list, which crosses as its elements alone — has no count to type.
    /// </summary>
    private void ReportMisplacedCount(ParameterSyntax parameter) =>
        Report("FLET1852",
            $"Extern parameter '{parameter.Identifier.Text}' cannot take 'count': only a list passed with its " +
            "element count has one, and a ref list crosses as its elements alone.",
            TextSpan.FromBounds(parameter.CountKeyword!.Span.Start, parameter.CountType!.Span.End));

    /// <summary>
    /// The C integer a list's count crosses as, and its spelling: the header's own type, so that <c>CLong</c>
    /// and <c>CULong</c> are <c>long</c> and <c>unsigned long</c> rather than the fixed-width type of their size.
    /// </summary>
    private static bool TryResolveExternCount(TypeReferenceSyntax countType, out FletExternScalar scalar,
        out string cName)
    {
        scalar = FletExternScalar.Void;
        cName = "size_t";
        if (!FletExternType.TryFromFletTypeName(countType.Name, allowVoid: false, out FletExternType type) ||
            type.IsList || type.IsNullable ||
            type.Scalar is not (FletExternScalar.Int8 or FletExternScalar.Int16 or FletExternScalar.Int32 or
                FletExternScalar.Int64 or FletExternScalar.UInt8 or FletExternScalar.UInt16 or
                FletExternScalar.UInt32 or FletExternScalar.UInt64))
            return false;
        scalar = type.Scalar;
        cName = countType.Name switch
        {
            FletTypeFacts.CLong => "long",
            FletTypeFacts.CULong => "unsigned long",
            _ => type.CScalarName
        };
        return true;
    }

    /// <summary>
    /// Whether the module being compiled is the bridge of a language the project's <c>interop</c> line embeds, binding
    /// that language's library: <c>interop python</c> authorizes <c>python3</c> for <c>froglet.python</c>, and nothing else.
    /// </summary>
    private bool InteropBridgeBinds(FletProjectManifest governing, string library) =>
        _currentModule.Source.GeneratedName is { } generated &&
        Froglet.Interop.FletForeignLanguages.FindByBridge(generated) is { } language &&
        language.NativeLibrary == library &&
        governing.Interop.Contains(language.Name, StringComparer.Ordinal);
}
