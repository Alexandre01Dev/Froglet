using System.Globalization;
using System.Text;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// The Froglet code behind <c>handle Name close release</c> (FROGLET_SPEC.md §14.6.2, "Handles"): for each handle a
/// <c>Disposable</c> class holding the pointer in a private field, and for each extern whose signature names a
/// handle a raw extern over <c>Pointer</c> plus a function of the declared name and signature that unwraps the
/// handles going in and wraps the ones coming back. The compiler appends it to the module
/// (<see cref="FletSourceSynthesis"/>), so the virtual machine, the IL tier and the C backend all run the same
/// ordinary Froglet, and declares no function for the lowered extern itself.
/// </summary>
/// <remarks>
/// <para>
/// A handle's pointer never reaches the program: only the code written here reads the private field — the compiler
/// lets the functions of a module's glue read the private fields of that glue's classes, and nothing else
/// (<see cref="GlueStart"/>). A disposed handle used again throws <c>FLET3107</c>; a second <c>dispose()</c> does
/// nothing; <c>Name()</c> is an empty handle, which is what a <c>ref</c> out-parameter is filled into.
/// </para>
/// <para>
/// Each piece of glue is preceded by a marker naming the declaration it was written for, so a diagnostic about the
/// glue — a library the manifest does not list, a symbol declared twice — points at the program's own text
/// (<see cref="OwnerSpan"/>).
/// </para>
/// </remarks>
internal static class FletExternGlueSynthesis
{
    /// <summary>The first line of a module's glue.</summary>
    public const string Header = "// @froglet-extern-glue";

    private const string OwnerMarker = "// @froglet-glue-owner ";

    /// <summary>The prefix of every name the glue declares, which a program cannot name (FLET1860).</summary>
    public const string ReservedPrefix = "__ffi_";

    /// <summary>The private field holding a handle's pointer.</summary>
    public const string PointerField = "__ffi_pointer";

    /// <summary>The error a handle used after <c>dispose()</c> throws.</summary>
    public const string UseAfterDisposeCode = "FLET3107";

    /// <summary>Reads a handle's pointer, or throws FLET3107.</summary>
    public static string LiveName(string handle) => $"__ffi_live_{handle}";

    private static string LiveOrNullName(string handle) => $"__ffi_live_or_null_{handle}";

    private static string WrapName(string handle) => $"__ffi_wrap_{handle}";

    private static string WrapOrNullName(string handle) => $"__ffi_wrap_or_null_{handle}";

    private static string CloseName(string handle) => $"__ffi_close_{handle}";

    private static string RawName(string function, int index) =>
        $"__ffi_raw_{index.ToString(CultureInfo.InvariantCulture)}_{function}";

    /// <summary>A module's handles and the externs that name one.</summary>
    internal sealed record Plan(
        IReadOnlyList<(ExternHandleDeclarationSyntax Handle, bool Exported)> Handles,
        IReadOnlyList<(FunctionDeclarationSyntax Function, bool Exported)> Lowered);

    /// <summary>
    /// The module's handle declarations and the top-level externs that name one of them, in source order; null
    /// when the module declares no handle.
    /// </summary>
    public static Plan? PlanOf(CompilationUnitSyntax root)
    {
        List<(ExternHandleDeclarationSyntax, bool)> handles = [];
        List<(FunctionDeclarationSyntax, bool)> externs = [];
        foreach (StatementSyntax statement in root.Statements)
        {
            bool exported = statement is ExportDeclarationSyntax;
            StatementSyntax declaration = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
            if (declaration is ExternHandleDeclarationSyntax handle)
                handles.Add((handle, exported));
            else if (declaration is FunctionDeclarationSyntax { IsExtern: true } function)
                externs.Add((function, exported));
        }
        if (handles.Count == 0)
            return null;
        HashSet<string> names = handles.Select(handle => handle.Item1.Identifier.Text).ToHashSet(StringComparer.Ordinal);
        return new Plan(handles, externs.Where(item => NamesHandle(item.Item1, names)).ToArray());
    }

    /// <summary>Whether an extern's parameters or result name one of <paramref name="handles"/>.</summary>
    public static bool NamesHandle(FunctionDeclarationSyntax function, IReadOnlySet<string> handles) =>
        function.Parameters.Any(parameter => MentionsHandle(parameter.Type, handles)) ||
        MentionsHandle(function.ReturnType, handles);

    private static bool MentionsHandle(TypeReferenceSyntax? type, IReadOnlySet<string> handles) =>
        type is not null &&
        (handles.Contains(type.BaseName) || type.TypeArguments.Any(argument => MentionsHandle(argument, handles)) ||
         MentionsHandle(type.FunctionReturnType, handles));

    /// <summary>
    /// Why an extern naming a handle cannot be lowered — the span and the message of its FLET1860 — or null when
    /// it can: a handle is a parameter (<c>h: H</c>, <c>h: H?</c>), a <c>ref</c> parameter (<c>ref h: H</c>) or the
    /// result (<c>H</c>, <c>H?</c>) of an extern of its own library.
    /// </summary>
    public static (TextSpan Span, string Message)? Problem(
        FunctionDeclarationSyntax function, IReadOnlyDictionary<string, ExternHandleDeclarationSyntax> handles)
    {
        string? library = function.ExternLibraryName;
        foreach (ParameterSyntax parameter in function.Parameters)
        {
            if (Check(parameter.Type, parameter.IsReference, isResult: false) is { } problem)
                return problem;
        }
        return Check(function.ReturnType, isReference: false, isResult: true);

        (TextSpan, string)? Check(TypeReferenceSyntax? type, bool isReference, bool isResult)
        {
            if (type is null)
                return null;
            if (!handles.TryGetValue(type.BaseName, out ExternHandleDeclarationSyntax? handle))
            {
                return MentionsHandle(type, handles.Keys.ToHashSet(StringComparer.Ordinal))
                    ? (type.Span, $"'{type.Name}' holds a handle, which crosses the C ABI only as itself: a " +
                                  "parameter, a ref parameter or the result.")
                    : null;
            }
            string name = type.BaseName;
            if (type.TypeArguments.Count > 0)
                return (type.Span, $"Handle '{name}' takes no type arguments.");
            if (!string.Equals(handle.LibraryName, library, StringComparison.Ordinal))
            {
                return (type.Span,
                    $"Handle '{name}' belongs to library \"{handle.LibraryName}\" and cannot be passed to or returned " +
                    $"by a function of \"{library}\": declare the function in \"{handle.LibraryName}\"'s extern block, " +
                    "or the handle in this one.");
            }
            if (isReference && type.IsNullable)
            {
                return (type.Span,
                    $"A ref handle is filled in place, so it is never null: declare 'ref ...: {name}' and pass a " +
                    $"handle, for example {name}(), which holds nothing until the library writes it.");
            }
            if (isResult && function.ExternFreeSymbol is not null)
                return (function.ExternFreeKeyword!.Span, $"A handle result is released by '{name}.dispose()', not by 'free'.");
            return null;
        }
    }

    /// <summary>
    /// The text appended to a module that declares handles, or null when it declares none. An extern whose handles
    /// are misused (<see cref="Problem"/>) gets no glue; the compiler reports it.
    /// </summary>
    public static string? Generate(SyntaxTree tree)
    {
        if (PlanOf(tree.Root) is not { } plan)
            return null;
        SourceText text = tree.Text;
        Dictionary<string, ExternHandleDeclarationSyntax> handles = new(StringComparer.Ordinal);
        foreach ((ExternHandleDeclarationSyntax handle, bool _) in plan.Handles)
            handles.TryAdd(handle.Identifier.Text, handle);

        StringBuilder glue = new();
        glue.Append('\n').Append(Header)
            .Append(": written by the compiler (FletExternGlueSynthesis) for this module's handles.\n");

        // A release function the program also declares keeps that declaration's C signature, so the two agree
        // (FLET1856 otherwise).
        Dictionary<string, FunctionDeclarationSyntax> declaredBySymbol = new(StringComparer.Ordinal);
        foreach (StatementSyntax statement in tree.Root.Statements)
        {
            if ((statement is ExportDeclarationSyntax export ? export.Declaration : statement) is
                FunctionDeclarationSyntax { IsExtern: true } function && function.ExternSymbolName is { } symbol)
            {
                declaredBySymbol.TryAdd(symbol, function);
            }
        }

        HashSet<string> written = new(StringComparer.Ordinal);
        foreach ((ExternHandleDeclarationSyntax handle, bool exported) in plan.Handles)
        {
            string name = handle.Identifier.Text;
            if (!written.Add(name) || handle.CloseSymbol.Text.Length == 0)
                continue;
            string closeResult = "Void";
            string closeParameter = FletTypeFacts.Pointer;
            if (declaredBySymbol.TryGetValue(handle.CloseSymbol.Text, out FunctionDeclarationSyntax? declared))
            {
                if (declared.ReturnType is { } returned)
                    closeResult = handles.ContainsKey(returned.BaseName) ? FletTypeFacts.Pointer : text.GetText(returned.Span);
                if (declared.Parameters is [{ Type: { } only }] && !handles.ContainsKey(only.BaseName))
                    closeParameter = text.GetText(only.Span);
            }
            Owner(glue, handle.Span);
            glue.Append(exported ? "export " : "").Append("class ").Append(name).Append(" : Disposable {\n")
                .Append("    private var ").Append(PointerField).Append(": Pointer? = null\n")
                .Append("    fun dispose() {\n")
                .Append("        Pointer? pointer = this.").Append(PointerField).Append('\n')
                .Append("        if (pointer != null) {\n")
                .Append("            this.").Append(PointerField).Append(" = null\n")
                .Append("            ").Append(CloseName(name)).Append("(pointer)\n")
                .Append("        }\n")
                .Append("    }\n")
                .Append("}\n");
            Owner(glue, handle.CloseSymbol.Span);
            glue.Append("extern ").Append(handle.Library.Text).Append(" fun ").Append(CloseName(name))
                .Append("(pointer: ").Append(closeParameter).Append("): ").Append(closeResult)
                .Append(" as \"").Append(handle.CloseSymbol.Text).Append("\"\n");
            Owner(glue, handle.Span);
            glue.Append("fun ").Append(LiveName(name)).Append("(handle: ").Append(name).Append("): Pointer {\n")
                .Append("    return handle.").Append(PointerField).Append(" ?? throw Error(\"").Append(UseAfterDisposeCode)
                .Append("\", \"This ").Append(name).Append(" was used after dispose(), which released it.\")\n")
                .Append("}\n")
                .Append("fun ").Append(LiveOrNullName(name)).Append("(handle: ").Append(name).Append("?): Pointer? {\n")
                .Append("    if (handle == null) {\n")
                .Append("        return null\n")
                .Append("    }\n")
                .Append("    return ").Append(LiveName(name)).Append("(handle)\n")
                .Append("}\n")
                .Append("fun ").Append(WrapName(name)).Append("(pointer: Pointer): ").Append(name).Append(" {\n")
                .Append("    ").Append(name).Append(" handle = ").Append(name).Append("()\n")
                .Append("    handle.").Append(PointerField).Append(" = pointer\n")
                .Append("    return handle\n")
                .Append("}\n")
                .Append("fun ").Append(WrapOrNullName(name)).Append("(pointer: Pointer?): ").Append(name).Append("? {\n")
                .Append("    if (pointer == null) {\n")
                .Append("        return null\n")
                .Append("    }\n")
                .Append("    return ").Append(WrapName(name)).Append("(pointer)\n")
                .Append("}\n");
        }

        int index = 0;
        foreach ((FunctionDeclarationSyntax function, bool exported) in plan.Lowered)
        {
            if (Problem(function, handles) is not null)
                continue;
            AppendLowered(glue, text, function, exported, handles, index++);
        }
        return glue.ToString();
    }

    private static void AppendLowered(StringBuilder glue, SourceText text, FunctionDeclarationSyntax function,
        bool exported, IReadOnlyDictionary<string, ExternHandleDeclarationSyntax> handles, int index)
    {
        string name = function.Identifier.Text;
        string symbol = function.ExternSymbolName ?? name;
        TypeReferenceSyntax? result = function.ReturnType;
        string? resultHandle = result is not null && handles.ContainsKey(result.BaseName) ? result.BaseName : null;

        // The release function of a handle, declared taking that handle: calling it is dispose() with the result.
        ExternHandleDeclarationSyntax? closes = handles.Values.FirstOrDefault(handle =>
            string.Equals(handle.CloseSymbol.Text, symbol, StringComparison.Ordinal) &&
            function.Parameters is [{ IsReference: false, Type: { IsNullable: false } only }] &&
            only.BaseName == handle.Identifier.Text);

        string raw = closes is not null ? CloseName(closes.Identifier.Text) : RawName(name, index);
        Owner(glue, function.Identifier.Span);
        if (closes is null)
        {
            glue.Append("extern ").Append(function.ExternLibrary!.Text).Append(" fun ").Append(raw).Append('(');
            for (int position = 0; position < function.Parameters.Count; position++)
            {
                ParameterSyntax parameter = function.Parameters[position];
                if (position > 0)
                    glue.Append(", ");
                bool isHandle = parameter.Type is { } type && handles.ContainsKey(type.BaseName);
                glue.Append(parameter.IsReference ? "ref " : "").Append(parameter.Identifier.Text).Append(": ")
                    .Append(isHandle
                        ? parameter.IsReference || parameter.Type!.IsNullable ? "Pointer?" : "Pointer"
                        : text.GetText(parameter.Type!.Span));
                if (parameter.CountType is { } count)
                    glue.Append(" count ").Append(text.GetText(count.Span));
            }
            glue.Append(')');
            if (result is not null)
            {
                glue.Append(": ").Append(resultHandle is not null
                    ? result.IsNullable ? "Pointer?" : "Pointer"
                    : text.GetText(result.Span));
            }
            glue.Append(" as \"").Append(symbol).Append('"');
            if (function.ExternFreeSymbol is { } free)
                glue.Append(" free ").Append(free.Text);
            glue.Append('\n');
        }

        // The function the program calls: the declared name, parameters (a ref handle passed as itself) and result.
        Owner(glue, function.Identifier.Span);
        glue.Append(exported ? "export " : "").Append("fun ").Append(name).Append('(');
        for (int position = 0; position < function.Parameters.Count; position++)
        {
            ParameterSyntax parameter = function.Parameters[position];
            if (position > 0)
                glue.Append(", ");
            bool isHandle = parameter.Type is { } type && handles.ContainsKey(type.BaseName);
            glue.Append(parameter.IsReference && !isHandle ? "ref " : "").Append(parameter.Identifier.Text);
            if (parameter.Type is { } written)
                glue.Append(": ").Append(text.GetText(written.Span));
            if (parameter.DefaultValue is { } fallback)
                glue.Append(" = ").Append(text.GetText(fallback.Span));
        }
        glue.Append(')');
        bool returns = result is not null && result.Name != FletTypeFacts.Void;
        if (result is not null)
            glue.Append(": ").Append(text.GetText(result.Span));
        glue.Append(" {\n");

        if (closes is not null)
        {
            string handle = function.Parameters[0].Identifier.Text;
            glue.Append("    Pointer __ffi_released = ").Append(LiveName(closes.Identifier.Text)).Append('(')
                .Append(handle).Append(")\n")
                .Append("    ").Append(handle).Append('.').Append(PointerField).Append(" = null\n")
                .Append("    ").Append(returns ? "return " : "").Append(raw).Append("(__ffi_released)\n")
                .Append("}\n");
            return;
        }

        List<string> arguments = [];
        List<string> writeBacks = [];
        foreach (ParameterSyntax parameter in function.Parameters)
        {
            string parameterName = parameter.Identifier.Text;
            string? handle = parameter.Type is { } type && handles.ContainsKey(type.BaseName) ? type.BaseName : null;
            if (handle is null)
            {
                arguments.Add(parameter.IsReference ? "ref " + parameterName : parameterName);
                continue;
            }
            if (parameter.IsReference)
            {
                // The library's `T **` is a slot holding the handle's pointer (NULL for an empty handle); what it
                // writes there is the handle's pointer afterwards.
                string slot = "__ffi_slot_" + parameterName;
                glue.Append("    Pointer? ").Append(slot).Append(" = ").Append(parameterName).Append('.')
                    .Append(PointerField).Append('\n');
                arguments.Add("ref " + slot);
                writeBacks.Add($"    {parameterName}.{PointerField} = {slot}\n");
                continue;
            }
            arguments.Add($"{(parameter.Type!.IsNullable ? LiveOrNullName(handle) : LiveName(handle))}({parameterName})");
        }

        string call = $"{raw}({string.Join(", ", arguments)})";
        if (writeBacks.Count == 0)
        {
            glue.Append("    ").Append(returns ? "return " : "").Append(Wrap(call)).Append('\n');
        }
        else
        {
            if (returns)
                glue.Append("    ").Append(text.GetText(result!.Span)).Append(" __ffi_result = ").Append(Wrap(call)).Append('\n');
            else
                glue.Append("    ").Append(call).Append('\n');
            foreach (string writeBack in writeBacks)
                glue.Append(writeBack);
            if (returns)
                glue.Append("    return __ffi_result\n");
        }
        glue.Append("}\n");

        string Wrap(string value) => resultHandle is null
            ? value
            : $"{(result!.IsNullable ? WrapOrNullName(resultHandle) : WrapName(resultHandle))}({value})";
    }

    private static void Owner(StringBuilder glue, TextSpan owner) =>
        glue.Append(OwnerMarker).Append(owner.Start.ToString(CultureInfo.InvariantCulture)).Append(' ')
            .Append(owner.Length.ToString(CultureInfo.InvariantCulture)).Append('\n');

    /// <summary>
    /// Where a module's glue starts — its header, appended after the program's own text — or -1 when the module
    /// has none. Only a module that declares a handle has glue; the text records where the compiler's appended
    /// text starts, so the header is the compiler's, whatever the program's comments or strings say.
    /// </summary>
    public static int GlueStart(SyntaxTree tree)
    {
        if (PlanOf(tree.Root) is null)
            return -1;
        string source = tree.Text.ToString();
        // The first header after the program's own text: the glue copies the program's literals after its header,
        // and the program's text may hold the header's words too.
        return tree.Text.AppendedAt is int appended
            ? source.IndexOf(Header, appended, StringComparison.Ordinal)
            : source.LastIndexOf(Header, StringComparison.Ordinal);
    }

    /// <summary>
    /// The span of the program's declaration a piece of glue was written for, given a position inside the glue;
    /// null when <paramref name="position"/> is before <paramref name="glueStart"/>.
    /// </summary>
    public static TextSpan? OwnerSpan(SourceText text, int glueStart, int position)
    {
        if (glueStart < 0 || position < glueStart)
            return null;
        string source = text.ToString();
        // The owner is the last marker the glue wrote before the position: a marker begins a line, and a program
        // literal the glue copied (a default value) may hold the marker's words mid-line.
        int from = Math.Min(position, source.Length - 1);
        int marker = source.LastIndexOf(OwnerMarker, from, StringComparison.Ordinal);
        while (marker > glueStart && source[marker - 1] != '\n')
            marker = source.LastIndexOf(OwnerMarker, marker - 1, StringComparison.Ordinal);
        if (marker < glueStart)
            return null;
        int numbers = marker + OwnerMarker.Length;
        int lineEnd = source.IndexOf('\n', numbers);
        string[] parts = source[numbers..(lineEnd < 0 ? source.Length : lineEnd)].Split(' ');
        return parts.Length == 2 &&
               int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int start) &&
               int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int length) &&
               (long)start + length <= glueStart
            ? new TextSpan(start, length)
            : null;
    }
}
