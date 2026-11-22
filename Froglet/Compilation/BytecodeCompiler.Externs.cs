using Froglet.Bytecode;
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
/// the host is the process the library is loaded into; and a project governed by <c>froglet.fletproj</c> has to
/// list each library with <c>native &lt;name&gt;</c>. A library package lists the libraries its own externs bind in
/// its own manifest, and the project consents by granting it the <c>ffi</c> capability (<c>frog.lock</c>), so a
/// dependency cannot start loading native code without the project saying so.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private readonly List<FletExternFunction> _externs = [];

    private void DeclareExternFunction(FunctionDeclarationSyntax function, bool isExported = false)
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

        int externId = TryCreateExtern(function, out FletExternFunction? declaration)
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
        TextSpan headerSpan = TextSpan.FromBounds(
            function.ExternKeyword!.Span.Start,
            function.ExternLibrary!.Span.End);
        bool valid = true;

        string? library = function.ExternLibraryName;
        if (string.IsNullOrWhiteSpace(library) || library.Contains('\0'))
        {
            Report("FLET1853", $"Extern function '{name}' needs a library name, for example extern \"m\".",
                function.ExternLibrary.Span);
            valid = false;
            library = null;
        }

        string symbol = function.ExternSymbolName ?? name;
        if (!IsCIdentifier(symbol))
        {
            Report("FLET1853",
                $"'{symbol}' is not a C symbol name; an extern binds to an identifier of letters, digits and " +
                "underscores.",
                function.ExternSymbol?.Span ?? function.Identifier.Span);
            valid = false;
        }

        if (_host.NativeLibraries is null)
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
        if (library is not null && governing is not null &&
            !governing.NativeLibraries.Contains(library, StringComparer.Ordinal))
        {
            Report("FLET1851",
                _currentModule.Source.Package is { } package
                    ? $"Package '{package.Name}' binds native library '{library}' without declaring it; its " +
                      $"{Path.GetFileName(governing.FilePath)} needs the line 'native {library}'."
                    : $"Native library '{library}' is not authorized by {Path.GetFileName(governing.FilePath)}; " +
                      $"add the line 'native {library}' to allow it.",
                function.ExternLibrary.Span);
            valid = false;
        }

        List<FletExternType> parameters = [];
        foreach (ParameterSyntax parameter in function.Parameters)
        {
            if (parameter.IsReference)
            {
                Report("FLET1855",
                    $"Extern parameter '{parameter.Identifier.Text}' cannot be a ref: a native function receives " +
                    "values, or a list as a pointer and a length.",
                    parameter.Span);
                valid = false;
                continue;
            }
            string? typeName = parameter.Type?.Name;
            if (TryResolveExternRecord(typeName, parameter.Type?.Span ?? parameter.Span, out FletExternType record,
                    out bool recordRefused))
            {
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
                    "which has no C representation; declare Bool, an Int or Float type, or a List of one.",
                    parameter.Type?.Span ?? parameter.Span);
                valid = false;
                continue;
            }
            if (type.IsList && !FletExternCalls.IsListElementSupported(type.Scalar))
            {
                Report("FLET1852",
                    $"Extern parameter '{parameter.Identifier.Text}' is a '{typeName}'; a list crosses the C ABI " +
                    "as a pointer to its own storage, which exists for a List of Bool or of a number type.",
                    parameter.Type?.Span ?? parameter.Span);
                valid = false;
                continue;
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
                "declare Void, Bool, or an Int or Float type.",
                function.ReturnType.Span);
            valid = false;
        }

        if (!valid)
            return false;

        declaration = new FletExternFunction(
            name,
            library!,
            symbol,
            parameters.ToArray(),
            returnType,
            _currentModule.Source.SourceIndex,
            function.Span);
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

        _externs.Add(declaration);
        return _externs.Count - 1;
    }

    /// <summary>
    /// The body of the function an extern compiles to: its parameters, the native call, and the result.
    /// </summary>
    private void CompileExternBody(FunctionBuilder function)
    {
        TextSpan span = function.Body.CloseBraceToken.Span;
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
}
