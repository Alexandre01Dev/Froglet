using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// Native functions with reified type parameters (<see cref="FletNativeFunctionInterface.TypeParameters"/>).
/// </summary>
/// <remarks>
/// <para>
/// Froglet generics are erased (<see cref="BytecodeCompiler"/>, Generics.cs), which is right for Froglet code and
/// wrong for a native that must build a value of a type it is only told about statically: a decoder asked for a
/// <c>List&lt;Point&gt;</c> has to know it is building Points. Such a native declares its type parameters, and at
/// each call the compiler resolves them like a generic Froglet call's — written out (<c>decode&lt;Point&gt;(b)</c>),
/// else unified from the arguments (<c>encode(point)</c>), else from the expected type, else <c>Any</c> — and
/// passes each one as a hidden leading String argument: the type's runtime contract name, the same text the
/// <c>CheckType</c> instruction carries, records named by their nominal runtime key.
/// </para>
/// <para>
/// Nothing else changes: the call is an ordinary <c>CallNative</c> whose argument count includes the hidden
/// arguments, so the virtual machine, the typed IL tier and the C backend need no case of their own.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    private static bool HasReifiedTypeParameters(NativeFunctionDescriptor? function) =>
        function?.Interface is { TypeParameters.Count: > 0 };

    private const string JsonDecodeName = "std.json.decode";

    private void ReportUntypedJsonDecode(TextSpan span) =>
        Report("FLET3306", "json.decode needs the type it reads written out: json.decode<Order>(text).", span);

    /// <summary>
    /// <c>json.decode&lt;T&gt;(text)</c> or <c>json.decode&lt;T&gt;(value)</c> with a <c>Json</c>: a call to the entry point
    /// FletJsonDecodeSynthesis wrote into the module for <c>T</c>, in place of the native. A <c>T</c> it could not
    /// write a decoder for is FLET3306, naming the types it reads.
    /// </summary>
    private bool TryCompileJsonDecode(GenericConstructionExpressionSyntax construction)
    {
        TypeReferenceSyntax type = construction.Type;
        if (type.IsNullable || !TryResolveNativeFunction(type.BaseName, out NativeFunctionDescriptor? native) ||
            native?.QualifiedName != JsonDecodeName)
        {
            return false;
        }
        if (type.TypeArguments.Count != 1 || construction.Arguments.Count != 1 ||
            construction.Arguments[0] is NamedArgumentSyntax)
        {
            Report("FLET3306", "json.decode takes one type and one argument: json.decode<Order>(text).", construction.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), construction.Span);
            return true;
        }
        TypeReferenceSyntax target = type.TypeArguments[0];
        ValidateTypeReference(target);
        string argumentType = InferExpressionType(construction.Arguments[0]);
        bool fromJson = argumentType == "Json";
        if (!fromJson && !IsTypeAssignableTo(argumentType, FletTypeFacts.String))
        {
            Report("FLET1216",
                $"json.decode reads a String or a Json, but received '{argumentType}'" +
                (argumentType == "Json?" ? " (check it for null first)." : "."),
                construction.Arguments[0].Span);
        }
        string entry = FletJsonDecodeSynthesis.EntryName(target.Name, fromJson);
        if (!TryResolveFunction(entry, out FunctionBuilder? function) || function is null)
        {
            Report("FLET3306",
                $"json.decode cannot read a '{target.Name}': it reads Int, Float, Bool, String, Json, List<…>, " +
                "Map<String, …>, optional types and the non-generic records declared in the same file.",
                target.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), construction.Span);
            return true;
        }
        CallExpressionSyntax call = new(
            new NameExpressionSyntax(new SyntaxToken(SyntaxKind.IdentifierToken, type.NameToken.Position, entry)),
            construction.OpenParenthesisToken, construction.Arguments, construction.CloseParenthesisToken);
        CompileFletFunctionCall(call, function, entry, new Dictionary<string, string>(StringComparer.Ordinal));
        return true;
    }

    private const string JsonEncodeName = "std.json.encode";

    /// <summary>
    /// <c>json.encode&lt;T&gt;(value)</c>: a call to the entry point FletJsonEncodeSynthesis wrote into the module for
    /// <c>T</c>, in place of the native; the entry's parameter checks the argument. A <c>T</c> it could not write an
    /// encoder for is FLET3306, naming the types it writes.
    /// </summary>
    private bool TryCompileJsonEncode(GenericConstructionExpressionSyntax construction)
    {
        TypeReferenceSyntax type = construction.Type;
        if (type.IsNullable || !TryResolveNativeFunction(type.BaseName, out NativeFunctionDescriptor? native) ||
            native?.QualifiedName != JsonEncodeName)
        {
            return false;
        }
        if (type.TypeArguments.Count != 1 || construction.Arguments.Count != 1 ||
            construction.Arguments[0] is NamedArgumentSyntax)
        {
            Report("FLET3306", "json.encode takes one type and one argument: json.encode<Order>(order).", construction.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), construction.Span);
            return true;
        }
        TypeReferenceSyntax target = type.TypeArguments[0];
        ValidateTypeReference(target);
        string entry = FletJsonEncodeSynthesis.EntryName(target.Name);
        if (!TryResolveFunction(entry, out FunctionBuilder? function) || function is null)
        {
            Report("FLET3306",
                $"json.encode cannot write a '{target.Name}': it writes Int, Float, Bool, String, Json, List<…>, " +
                "Map<String, …>, optional types and the non-generic records declared in the same file.",
                target.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), construction.Span);
            return true;
        }
        CallExpressionSyntax call = new(
            new NameExpressionSyntax(new SyntaxToken(SyntaxKind.IdentifierToken, type.NameToken.Position, entry)),
            construction.OpenParenthesisToken, construction.Arguments, construction.CloseParenthesisToken);
        CompileFletFunctionCall(call, function, entry, new Dictionary<string, string>(StringComparer.Ordinal));
        return true;
    }

    /// <summary>
    /// <c>json.encode(value)</c> without its type: the entry of the argument's static type, which
    /// FletJsonEncodeSynthesis wrote for the scalars, Json and every record the file declares. Another type
    /// (a List, a Map, an optional) is FLET3306: write it, <c>json.encode&lt;List&lt;Row&gt;&gt;(rows)</c>.
    /// </summary>
    private bool TryCompileUntypedJsonEncode(CallExpressionSyntax call, NativeFunctionDescriptor function, string? expectedType)
    {
        if (function.QualifiedName != JsonEncodeName)
            return false;
        if (call.Arguments.Count != 1 || call.Arguments[0] is NamedArgumentSyntax)
        {
            Report("FLET3306", "json.encode takes one argument: json.encode(order).", call.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return true;
        }
        string valueType = InferExpressionType(call.Arguments[0]);
        string entry = FletJsonEncodeSynthesis.EntryName(valueType);
        if (!TryResolveFunction(entry, out FunctionBuilder? encoder) || encoder is null)
        {
            Report("FLET3306", valueType == FletTypeFacts.Any
                    ? "json.encode cannot tell this value's type: write it, json.encode<Order>(value)."
                    : $"json.encode without its type writes Int, Float, Bool, String, Json and the non-generic records " +
                      $"declared in the same file, not a '{valueType}': write the type, json.encode<{valueType}>(value).",
                call.Arguments[0].Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return true;
        }
        CompileRedirectedCall(call, encoder, entry, expectedType);
        return true;
    }

    /// <summary>
    /// std.dom's <c>bind(element, value)</c> and <c>list(parent, items, key, render)</c>: a call to the Froglet
    /// FletDomSynthesis wrote into the module, <c>__db_&lt;T&gt;</c> for a value of type <c>T</c> (a record the file
    /// declares, or a Json) and <c>__dom_list</c>, in place of the native.
    /// </summary>
    private bool TryCompileDomHelperCall(CallExpressionSyntax call, NativeFunctionDescriptor function, string? expectedType)
    {
        if (TryCompileTraceMeasureCall(call, function, expectedType))
            return true;
        string entry;
        if (function.QualifiedName == StandardLibrary.Dom.DomApi.ModuleName + ".bind")
        {
            if (call.Arguments.Count != 2 || call.Arguments.Any(argument => argument is NamedArgumentSyntax))
            {
                Report("FLET1205", "bind takes an element and a value: dom.bind(row, item).", call.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
                return true;
            }
            string valueType = InferExpressionType(call.Arguments[1]);
            entry = FletDomSynthesis.BindName(valueType);
            if (!TryResolveFunction(entry, out FunctionBuilder? bind) || bind is null)
            {
                Report("FLET3306",
                    $"dom.bind reads a record declared in this file or a Json, not a '{valueType}'" +
                    (valueType.EndsWith('?') ? " (check it for null first)." : "."),
                    call.Arguments[1].Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
                return true;
            }
            CompileRedirectedCall(call, bind, entry, expectedType);
            return true;
        }
        if (function.QualifiedName == StandardLibrary.Dom.DomApi.ModuleName + ".list")
        {
            if (call.Arguments.Count != 4 || call.Arguments.Any(argument => argument is NamedArgumentSyntax))
            {
                Report("FLET1205", "list takes a parent, the items, a key and a render: dom.list(parent, items, key, render).",
                    call.Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
                return true;
            }
            string itemsType = InferExpressionType(call.Arguments[1]);
            string element = FletTypeFacts.TryGetListElementType(itemsType, out string listed) ? listed : itemsType;
            entry = FletDomSynthesis.ListName(element);
            if (!TryResolveFunction(entry, out FunctionBuilder? list) || list is null)
            {
                Report("FLET3306",
                    $"dom.list takes a List of a record declared in this file, of Json, String or Int, not a '{itemsType}'.",
                    call.Arguments[1].Span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
                return true;
            }
            CompileRedirectedCall(call, list, entry, expectedType);
            return true;
        }
        return false;
    }

    /// <summary>
    /// std.trace's <c>measure(name, body)</c>: a call to the function FletTraceSynthesis wrote into the module, which
    /// ends the measure on every way out of the body. The web build keeps the native (a JavaScript try/finally).
    /// </summary>
    private bool TryCompileTraceMeasureCall(CallExpressionSyntax call, NativeFunctionDescriptor function, string? expectedType)
    {
        if (function.QualifiedName != StandardLibrary.Trace.TraceApi.ModuleName + ".measure" ||
            _host.BuildTarget == FletBuildTarget.Web)
        {
            return false;
        }
        if (call.Arguments.Count != 2 || call.Arguments.Any(argument => argument is NamedArgumentSyntax))
        {
            Report("FLET1205", "measure takes a name and a block: trace.measure(\"phase\", fun() { ... }).", call.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            return true;
        }
        if (!TryResolveFunction(FletTraceSynthesis.MeasureName, out FunctionBuilder? measure) || measure is null)
            return false;
        CompileRedirectedCall(call, measure, FletTraceSynthesis.MeasureName, expectedType);
        return true;
    }

    private void CompileRedirectedCall(CallExpressionSyntax call, FunctionBuilder function, string name, string? expectedType)
    {
        CallExpressionSyntax redirected = new(
            new NameExpressionSyntax(new SyntaxToken(SyntaxKind.IdentifierToken, call.Target.Span.Start, name)),
            call.OpenParenthesisToken, call.Arguments, call.CloseParenthesisToken);
        CompileFunctionCallSite(redirected, function, name, expectedType);
    }

    /// <summary>Resolves the type arguments of a call to a native function with reified type parameters.</summary>
    private IReadOnlyDictionary<string, string> GetNativeTypeArguments(
        CallExpressionSyntax call, NativeFunctionDescriptor function, string? expectedType)
    {
        FletNativeFunctionInterface functionInterface = function.Interface!;
        IReadOnlyList<string> parameters = functionInterface.TypeParameters;
        expectedType ??= GetExpectedTypeHint(call);
        if (TryGetCachedInstantiation(call, expectedType, out IReadOnlyDictionary<string, string> cached))
            return cached;

        Dictionary<string, List<string>> observations = new(StringComparer.Ordinal);
        int count = Math.Min(call.Arguments.Count, functionInterface.Parameters.Count);
        for (int index = 0; index < count; index++)
        {
            ExpressionSyntax argument = call.Arguments[index] is NamedArgumentSyntax named
                ? named.Expression
                : call.Arguments[index];
            GenericTypeNames.Unify(functionInterface.Parameters[index].TypeName, InferExpressionType(argument),
                parameters, observations);
        }
        return CompleteInstantiation(call, expectedType, parameters, ResolveObservations(parameters, observations),
            functionInterface.ReturnTypeName, _currentModule, FletTypeFacts.Any);
    }

    /// <summary>The static result of a reified native call: its declared return type, instantiated.</summary>
    private string InferReifiedNativeCallType(
        CallExpressionSyntax call, NativeFunctionDescriptor function, IReadOnlyDictionary<string, string>? explicitArguments)
    {
        string declared = function.ReturnTypeName ?? FletTypeFacts.Any;
        return GenericTypeNames.Substitute(declared, explicitArguments ?? GetNativeTypeArguments(call, function, null));
    }

    /// <summary>Compiles <c>decode&lt;Point&gt;(bytes)</c> when <c>decode</c> is a native with type parameters.</summary>
    private bool TryCompileReifiedNativeConstruction(GenericConstructionExpressionSyntax construction)
    {
        TypeReferenceSyntax type = construction.Type;
        if (type.IsNullable || !TryResolveNativeFunction(type.BaseName, out NativeFunctionDescriptor? function) ||
            !HasReifiedTypeParameters(function))
        {
            return false;
        }

        IReadOnlyList<string> parameters = function!.Interface!.TypeParameters;
        if (type.TypeArguments.Count != parameters.Count)
        {
            Report("FLET1278",
                $"Native function '{type.BaseName}' requires {parameters.Count} type argument(s): " +
                $"{type.BaseName}<{string.Join(", ", parameters)}>.",
                type.Span);
        }
        foreach (TypeReferenceSyntax argument in type.TypeArguments)
            ValidateTypeReference(argument);
        Dictionary<string, string> typeArguments = new(StringComparer.Ordinal);
        for (int index = 0; index < parameters.Count; index++)
        {
            typeArguments[parameters[index]] = index < type.TypeArguments.Count
                ? ResolveVisibleTypeName(_currentModule, type.TypeArguments[index].Name)
                : FletTypeFacts.Any;
        }
        CompileReifiedNativeCall(CreateExplicitCall(construction), type.BaseName, function, typeArguments);
        return true;
    }

    private bool TryInferReifiedNativeConstructionType(GenericConstructionExpressionSyntax construction,
        out string typeName)
    {
        typeName = FletTypeFacts.Any;
        TypeReferenceSyntax type = construction.Type;
        if (type.IsNullable || !TryResolveNativeFunction(type.BaseName, out NativeFunctionDescriptor? function) ||
            !HasReifiedTypeParameters(function))
        {
            return false;
        }
        IReadOnlyList<string> parameters = function!.Interface!.TypeParameters;
        Dictionary<string, string> typeArguments = new(StringComparer.Ordinal);
        for (int index = 0; index < parameters.Count; index++)
        {
            typeArguments[parameters[index]] = index < type.TypeArguments.Count
                ? ResolveVisibleTypeName(_currentModule, type.TypeArguments[index].Name)
                : FletTypeFacts.Any;
        }
        typeName = InferReifiedNativeCallType(CreateExplicitCall(construction), function, typeArguments);
        return true;
    }

    /// <summary>
    /// Emits the hidden type arguments, then the visible ones, then the call. Arity and argument types are checked
    /// against the instantiated signature.
    /// </summary>
    private void CompileReifiedNativeCall(CallExpressionSyntax call, string functionName,
        NativeFunctionDescriptor function, IReadOnlyDictionary<string, string> typeArguments)
    {
        FletNativeFunctionInterface functionInterface = function.Interface!;
        call = RejectNamedArguments(call, "native functions take positional arguments only.");
        int hidden = functionInterface.TypeParameters.Count;
        int argumentCount = call.Arguments.Count;
        int minimum = function.MinimumArguments - hidden;
        int maximum = function.MaximumArguments - hidden;
        if (argumentCount < minimum || argumentCount > maximum)
        {
            string expected = minimum == maximum ? minimum.ToString() : $"between {minimum} and {maximum}";
            Report("FLET1205",
                $"Function '{functionName}' expects {expected} argument(s), but received {argumentCount}.",
                call.Span);
        }

        foreach (string parameter in functionInterface.TypeParameters)
        {
            string typeArgument = typeArguments.TryGetValue(parameter, out string? argument)
                ? argument
                : FletTypeFacts.Any;
            Emit(OpCode.LoadConstant,
                AddConstant(FletValue.FromString(EncodeRuntimeTypeName(_currentModule, typeArgument))), call.Span);
        }
        CompileNativeArguments(call, functionInterface);

        for (int index = 0; index < argumentCount && index < functionInterface.Parameters.Count; index++)
        {
            FletNativeParameterInfo parameter = functionInterface.Parameters[index];
            string parameterType = GenericTypeNames.Substitute(parameter.TypeName, typeArguments);
            string argumentType = InferExpressionType(call.Arguments[index]);
            if (IsTypeAssignableTo(argumentType, parameterType))
                continue;
            Report("FLET1216",
                $"Argument for native parameter '{parameter.Name}' expects '{parameterType}', " +
                $"but received '{argumentType}'.",
                call.Arguments[index].Span);
        }

        _instructions.Add(new Instruction(
            OpCode.CallNative,
            function.Id,
            argumentCount + hidden,
            call.Span,
            _currentModule.Source.SourceIndex));
    }
}
