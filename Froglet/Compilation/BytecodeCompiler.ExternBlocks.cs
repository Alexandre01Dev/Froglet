using System.Globalization;
using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// The members of <c>extern "library" { ... }</c> that are not functions: <c>handle Name close release</c> and
/// <c>const NAME: Type = literal</c> (FROGLET_SPEC.md §14.6.1–14.6.2).
/// </summary>
/// <remarks>
/// <para>
/// A handle is Froglet code the compiler appended to the module (<see cref="FletExternGlueSynthesis"/>): a class, and
/// for each extern naming it a function of the declared signature over a raw extern of <c>Pointer</c>s. The
/// compiler's part is small. It declares no function for the extern the glue replaces; it lets the glue's functions
/// read the glue's private pointer fields, and nothing else read them; it points every diagnostic about the glue at
/// the declaration the glue was written for; and it refuses a handle used where it cannot cross (FLET1860).
/// </para>
/// <para>
/// A constant is a literal written at each use, as a constant module's member is, so a module that cannot run
/// top-level code (an included one) can still name its library's numbers. A <c>Pointer</c> constant is the only way
/// to write a sentinel address, and only from a non-zero integer literal.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private readonly Dictionary<ModuleState, int> _glueStarts = [];
    private readonly Dictionary<ModuleState, Dictionary<string, ExternConstant>> _externConstants = [];
    private readonly Dictionary<ModuleState, Dictionary<string, ExternHandleDeclarationSyntax>> _externHandles = [];

    /// <summary>Where the current module's glue starts, or -1: <see cref="SetCurrentModule"/> keeps it.</summary>
    private int _currentGlueStart = -1;

    private sealed record ExternConstant(string Name, string TypeName, FletValue Value, TextSpan Span);

    /// <summary>Where the module's extern glue starts, or -1 when it has none.</summary>
    private int GlueStartOf(ModuleState module)
    {
        if (!_glueStarts.TryGetValue(module, out int start))
        {
            start = FletExternGlueSynthesis.GlueStart(module.Source.SyntaxTree);
            _glueStarts[module] = start;
        }
        return start;
    }

    private bool IsInGlue(ModuleState module, int position)
    {
        int start = GlueStartOf(module);
        return start >= 0 && position >= start;
    }

    /// <summary>A span inside the current module's glue, moved to the declaration the glue was written for.</summary>
    private TextSpan MapGlueSpan(TextSpan span)
    {
        if (_syntheticSpan is { } synthetic)
            return synthetic;
        int start = GlueStartOf(_currentModule);
        if (start < 0 || span.Start < start)
            return span;
        return FletExternGlueSynthesis.OwnerSpan(_currentModule.Source.SyntaxTree.Text, start, span.Start) ?? span;
    }

    /// <summary>
    /// Whether the function being compiled is a module's extern glue reading a private field of that glue's own
    /// handle class — the one place a handle's pointer is read.
    /// </summary>
    private bool IsGlueAccess(FieldBuilder field)
    {
        FunctionBuilder? function = _currentFunction ?? _currentValidationFunction;
        while (function?.Parent is not null)
            function = function.Parent;
        if (function is null || field.DeclaringType is not { } owner || !ReferenceEquals(owner.Module, function.Module))
            return false;
        return IsInGlue(function.Module, function.DeclarationSpan.Start) && IsInGlue(owner.Module, owner.NameSpan.Start);
    }

    /// <summary>
    /// A name of the program's own text that starts with <c>__ffi_</c>: the prefix is the handle glue's, whose
    /// functions read a handle's pointer, wrap a pointer in a new handle and release it. A program that called them
    /// could hold one pointer in two handles or release it twice, so it cannot name them (FLET1860).
    /// </summary>
    private void RefuseGlueNames(SourceModule module)
    {
        int glue = GlueStartOf(_currentModule);
        foreach (StatementSyntax statement in module.SyntaxTree.Root.Statements)
        {
            if (glue >= 0 && statement.Span.Start >= glue)
                break;
            foreach (NameExpressionSyntax name in statement.DescendantsAndSelf().OfType<NameExpressionSyntax>())
            {
                if (name.IdentifierToken.Text.StartsWith(FletExternGlueSynthesis.ReservedPrefix, StringComparison.Ordinal))
                {
                    Report("FLET1860",
                        $"'{name.IdentifierToken.Text}' is a name of the compiler's handle code: names starting with " +
                        $"'{FletExternGlueSynthesis.ReservedPrefix}' are reserved, and a handle is used only through its " +
                        "externs and dispose().",
                        name.IdentifierToken.Span);
                }
            }
        }
    }

    private Dictionary<string, ExternHandleDeclarationSyntax> HandlesOf(ModuleState module)
    {
        if (_externHandles.TryGetValue(module, out Dictionary<string, ExternHandleDeclarationSyntax>? handles))
            return handles;
        handles = new Dictionary<string, ExternHandleDeclarationSyntax>(StringComparer.Ordinal);
        if (FletExternGlueSynthesis.PlanOf(module.Source.SyntaxTree.Root) is { } plan)
        {
            foreach ((ExternHandleDeclarationSyntax handle, bool _) in plan.Handles)
                handles.TryAdd(handle.Identifier.Text, handle);
        }
        _externHandles[module] = handles;
        return handles;
    }

    /// <summary>
    /// An extern of the program's own text naming one of the module's handles: the glue declares its function, so
    /// the compiler declares none — unless the handle cannot cross there (FLET1860), when the extern is declared
    /// broken so that its callers still resolve.
    /// </summary>
    /// <returns>Whether the extern was handled here.</returns>
    private bool TryDeclareLoweredExtern(FunctionDeclarationSyntax function, bool isExported)
    {
        if (IsInGlue(_currentModule, function.Span.Start))
            return false;
        Dictionary<string, ExternHandleDeclarationSyntax> handles = HandlesOf(_currentModule);
        if (handles.Count == 0 || !FletExternGlueSynthesis.NamesHandle(function, handles.Keys.ToHashSet(StringComparer.Ordinal)))
            return false;
        if (FletExternGlueSynthesis.Problem(function, handles) is not { } problem)
            return true;
        Report("FLET1860", problem.Message, problem.Span);
        DeclareExternFunction(function, isExported, refused: true);
        return true;
    }

    private void ValidateExternHandle(ExternHandleDeclarationSyntax handle)
    {
        string name = handle.Identifier.Text;
        Dictionary<string, ExternHandleDeclarationSyntax> handles = HandlesOf(_currentModule);
        if (handles.TryGetValue(name, out ExternHandleDeclarationSyntax? first) && !ReferenceEquals(first, handle))
            Report("FLET1860", $"Handle '{name}' is already declared in this module.", handle.Identifier.Span);
        if (FletTypeFacts.IsBuiltIn(name))
            Report("FLET1860", $"'{name}' is a built-in type and cannot name a handle.", handle.Identifier.Span);
        // A close symbol that is not a C name is FLET1853 once, from the release extern the glue writes for it.
    }

    // ------------------------------------------------------------------------------------------------- constants

    /// <remarks>
    /// An exported constant is importable like an exported function (<c>import raw.{SQLITE_OK}</c>, <c>import raw.*</c>
    /// or <c>include raw</c>), and the importing module reads the same literal (<see cref="LinkExternConstantImport"/>).
    /// </remarks>
    private void DeclareExternConstant(ExternConstantDeclarationSyntax constant)
    {
        string name = constant.Identifier.Text;
        if (!_externConstants.TryGetValue(_currentModule, out Dictionary<string, ExternConstant>? constants))
            _externConstants[_currentModule] = constants = new Dictionary<string, ExternConstant>(StringComparer.Ordinal);
        if (constants.ContainsKey(name) || IsDeclaredUserTypeName(_currentModule, name))
        {
            Report("FLET1861", $"Extern constant '{name}' conflicts with an existing declaration.",
                constant.Identifier.Span);
            return;
        }

        string typeName = constant.Type.Name;
        if (TryEvaluateExternConstant(constant, typeName, out FletValue value, out string? problem))
            constants[name] = new ExternConstant(name, typeName, value, constant.Span);
        else
            Report("FLET1861", problem!, constant.Value.Span);
    }

    private static bool TryEvaluateExternConstant(ExternConstantDeclarationSyntax constant, string typeName,
        out FletValue value, out string? problem)
    {
        value = FletValue.Null;
        problem = null;
        string name = constant.Identifier.Text;
        object? literal = LiteralOf(constant.Value);

        if (typeName == FletTypeFacts.Pointer)
        {
            if (literal is not long address)
            {
                problem = $"Pointer constant '{name}' needs an integer literal: the sentinel address, such as -1.";
                return false;
            }
            if (address == 0)
            {
                problem = $"Pointer constant '{name}' cannot be 0, which is NULL: declare the parameter 'Pointer?' " +
                          "and pass null.";
                return false;
            }
            value = FletValue.FromInteger(address);
            return true;
        }
        if (typeName == FletTypeFacts.Bool)
        {
            if (literal is not bool flag)
            {
                problem = $"Bool constant '{name}' needs true or false.";
                return false;
            }
            value = FletValue.FromBoolean(flag);
            return true;
        }
        if (typeName == FletTypeFacts.String)
        {
            if (literal is not string text)
            {
                problem = $"String constant '{name}' needs a string literal without interpolation.";
                return false;
            }
            value = FletValue.FromString(text);
            return true;
        }
        if (FletTypeFacts.TryGetNumericType(typeName, out FletNumericType? numeric) && numeric is not null)
        {
            if (numeric.IsInteger)
            {
                if (literal is not long integer || !numeric.Contains(integer))
                {
                    problem = literal is long
                        ? $"{literal} is outside the range of {typeName}, the type of constant '{name}'."
                        : $"{typeName} constant '{name}' needs an integer literal.";
                    return false;
                }
                value = FletValue.FromInteger(integer);
                return true;
            }
            double? real = literal switch { double number => number, long integer => integer, _ => null };
            if (real is null)
            {
                problem = $"{typeName} constant '{name}' needs a number literal.";
                return false;
            }
            if (!numeric.Contains(real.Value))
            {
                problem = $"{real.Value.ToString(CultureInfo.InvariantCulture)} is outside the range of {typeName}, " +
                          $"the type of constant '{name}'.";
                return false;
            }
            value = FletValue.FromFloat(real.Value);
            return true;
        }
        problem = $"Extern constant '{name}' has type '{typeName}'; a constant is a Bool, a number type, a String or " +
                  "a Pointer.";
        return false;
    }

    /// <summary>
    /// An import of another module's exported extern constant: the importing module reads the same literal under the
    /// local name. A local name already taken is FLET1308, as for any import.
    /// </summary>
    /// <returns>Whether the import named an extern constant.</returns>
    private bool LinkExternConstantImport(ModuleState module, ResolvedModuleImport import)
    {
        if (import.SourceModule is null ||
            !_externConstants.TryGetValue(_modules[import.SourceModule], out Dictionary<string, ExternConstant>? exported) ||
            !exported.TryGetValue(import.SourceSymbolName!, out ExternConstant? constant))
            return false;
        if (!_externConstants.TryGetValue(module, out Dictionary<string, ExternConstant>? constants))
            _externConstants[module] = constants = new Dictionary<string, ExternConstant>(StringComparer.Ordinal);
        bool taken = module.Functions.ContainsKey(import.LocalName) || module.NativeFunctions.ContainsKey(import.LocalName) ||
                     module.Classes.ContainsKey(import.LocalName) || module.Records.ContainsKey(import.LocalName) ||
                     constants.TryGetValue(import.LocalName, out ExternConstant? existing) && !ReferenceEquals(existing, constant);
        if (taken)
            Report("FLET1308", $"Import name '{import.LocalName}' conflicts with another symbol.", import.Span);
        else
            constants[import.LocalName] = constant;
        return true;
    }

    /// <summary>The value of a literal, a negated number literal, or null for anything else.</summary>
    private static object? LiteralOf(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal => literal.Value switch
        {
            int small => (long)small,
            var other => other
        },
        ParenthesizedExpressionSyntax parenthesized => LiteralOf(parenthesized.Expression),
        UnaryExpressionSyntax { OperatorToken.Kind: SyntaxKind.MinusToken } negated => LiteralOf(negated.Operand) switch
        {
            long integer and not long.MinValue => -integer,
            double real => -real,
            _ => null
        },
        _ => null
    };

    /// <summary>The extern constant a name reads, unless a variable of that name is in scope and shadows it.</summary>
    private bool TryResolveExternConstant(NameExpressionSyntax name, out ExternConstant? constant)
    {
        constant = null;
        string identifier = name.IdentifierToken.Text;
        if (!_externConstants.TryGetValue(_currentModule, out Dictionary<string, ExternConstant>? constants) ||
            !constants.TryGetValue(identifier, out ExternConstant? found) || TryLookupVariable(identifier, out _))
            return false;
        constant = found;
        return true;
    }

    private bool TryCompileExternConstant(NameExpressionSyntax name)
    {
        if (!TryResolveExternConstant(name, out ExternConstant? constant))
            return false;
        Emit(OpCode.LoadConstant, AddConstant(constant!.Value), name.Span);
        return true;
    }

    private bool TryInferExternConstantType(NameExpressionSyntax name, out string typeName)
    {
        bool resolved = TryResolveExternConstant(name, out ExternConstant? constant);
        typeName = resolved ? constant!.TypeName : string.Empty;
        return resolved;
    }

    /// <summary>A name the program cannot assign: an extern constant is a literal, not a variable.</summary>
    private bool IsExternConstantName(string identifier) =>
        _externConstants.TryGetValue(_currentModule, out Dictionary<string, ExternConstant>? constants) &&
        constants.ContainsKey(identifier) && !TryLookupVariable(identifier, out _);
}
