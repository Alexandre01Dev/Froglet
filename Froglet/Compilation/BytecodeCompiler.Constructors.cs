using Froglet.Bytecode;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

// Named constructors (init polar(...), called Point.polar(...)), super(...) and super.name(...) as the first
// statement of a constructor, and named constructors used as function values.
internal sealed partial class BytecodeCompiler
{
    /// <summary>The <c>super(...)</c> call that opens the constructor being compiled, the only one allowed.</summary>
    private CallExpressionSyntax? _leadingSuperConstructorCall;

    /// <summary>The generated function each named constructor becomes when it is used as a value.</summary>
    private readonly Dictionary<FunctionBuilder, FunctionBuilder> _constructorThunks = [];

    /// <summary>Whether <paramref name="memberAccess"/> names a named constructor: <c>Point.polar</c>.</summary>
    private bool IsNamedConstructorReference(MemberAccessExpressionSyntax memberAccess) =>
        TryResolveTypeReceiver(memberAccess.Receiver, out ClassBuilder? type) && type is not null &&
        type.NamedConstructors.ContainsKey(memberAccess.NameToken.Text);

    /// <summary>The base class's named constructor <paramref name="name"/>, seen from the enclosing class.</summary>
    private bool TryResolveSuperConstructor(string name, out FunctionBuilder? constructor)
    {
        constructor = null;
        ClassBuilder? baseClass = GetLexicalDeclaringClass()?.BaseClass;
        if (baseClass is null || !baseClass.NamedConstructors.TryGetValue(name, out List<FunctionBuilder>? named))
            return false;
        constructor = named[0];
        return true;
    }

    private CallExpressionSyntax? FindLeadingSuperConstructorCall(FunctionBuilder constructor)
    {
        if (constructor.Body.Statements.FirstOrDefault() is not ExpressionStatementSyntax
            {
                Expression: CallExpressionSyntax call
            })
        {
            return null;
        }
        return call.Target switch
        {
            NameExpressionSyntax { IdentifierToken.Kind: SyntaxKind.SuperKeyword } => call,
            MemberAccessExpressionSyntax
            {
                Receiver: NameExpressionSyntax { IdentifierToken.Kind: SyntaxKind.SuperKeyword }
            } member when TryResolveSuperConstructor(member.NameToken.Text, out _) => call,
            _ => null
        };
    }

    /// <summary>
    /// Compiles <c>super(...)</c> (<paramref name="name"/> null) or <c>super.name(...)</c>: runs a base-class
    /// constructor on <c>this</c>. It leaves the constructor's result on the stack, like any call, for the
    /// expression statement to pop.
    /// </summary>
    private void CompileSuperConstructorCall(CallExpressionSyntax call, string? name)
    {
        string shown = name is null ? "super(...)" : $"super.{name}(...)";
        FunctionBuilder? current = _currentFunction;
        if (current is not { IsConstructor: true } || !ReferenceEquals(call, _leadingSuperConstructorCall) ||
            !TryLookupVariable("this", out VariableSymbol? thisSymbol) || thisSymbol is null)
        {
            Report("FLET1446", $"'{shown}' can only be the first statement of a constructor.", call.Span);
            CompileDiscardedArguments(call);
            return;
        }

        ClassBuilder declaringClass = current.DeclaringClass!;
        ClassBuilder? baseClass = declaringClass.BaseClass;
        if (baseClass is null)
        {
            Report("FLET1446",
                $"'{shown}' needs a base class: class '{declaringClass.Name}' does not extend a user class.",
                call.Span);
            CompileDiscardedArguments(call);
            return;
        }

        List<FunctionBuilder> targets = name is null ? baseClass.UnnamedConstructors : baseClass.NamedConstructors[name];
        if (targets.Count > 1)
        {
            CompileOverloadedCall(call, name is null ? $"{baseClass.Name}.init" : $"{baseClass.Name}.{name}",
                targets.Select(ConstructorCandidate).ToList(), null,
                (boundCall, _, candidate) => CompileSuperConstructorCallTo(
                    boundCall, baseClass, name, (FunctionBuilder)candidate.Callee, thisSymbol));
            return;
        }
        CompileSuperConstructorCallTo(call, baseClass, name, targets.FirstOrDefault(), thisSymbol);
    }

    private void CompileSuperConstructorCallTo(
        CallExpressionSyntax call, ClassBuilder baseClass, string? name, FunctionBuilder? target,
        VariableSymbol thisSymbol)
    {
        string description = name is null
            ? $"Constructor '{baseClass.Name}'"
            : $"Constructor '{baseClass.Name}.{name}'";
        if (target is null)
        {
            // A base class that declares no unnamed constructor has nothing to run; super() accepts no arguments.
            call = RejectNamedArguments(call, $"base class '{baseClass.Name}' declares no constructor.");
            if (call.Arguments.Count > 0)
            {
                Report("FLET1205",
                    $"{description} expects 0 argument(s), but received {call.Arguments.Count}.", call.Span);
            }
            foreach (ExpressionSyntax argument in call.Arguments)
            {
                CompileValueArgument(argument);
                Emit(OpCode.Pop, argument.Span);
            }
            EmitLoad(thisSymbol, call.Span);
            return;
        }

        call = BindCallArguments(call, target.Parameters, description, out bool missing);
        if (!missing && !IsArityValid(call, target.Parameters))
        {
            Report("FLET1205",
                $"{description} expects {DescribeExpectedArguments(target.Parameters)} argument(s), but received " +
                $"{call.Arguments.Count}.",
                call.Span);
        }
        EmitLoad(thisSymbol, call.Target.Span);
        CompileFunctionArguments(call, target);
        ValidateFunctionArguments(call, target);
        _instructions.Add(new Instruction(
            OpCode.CallFlet,
            target.Id,
            call.Arguments.Count + 1,
            call.Span,
            _currentModule.Source.SourceIndex));
    }

    private void CompileDiscardedArguments(CallExpressionSyntax call)
    {
        foreach (ExpressionSyntax argument in call.Arguments)
        {
            CompileValueArgument(argument);
            Emit(OpCode.Pop, argument.Span);
        }
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
    }

    /// <summary>
    /// <c>Point.polar</c> used as a value: a function that allocates a <c>Point</c> and runs that constructor.
    /// </summary>
    private void CompileConstructorValue(ClassBuilder classBuilder, FunctionBuilder constructor, TextSpan span)
    {
        if (classBuilder.IsAbstract)
        {
            Report("FLET1428", $"Abstract class '{classBuilder.Name}' cannot be instantiated.", span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
            return;
        }
        Emit(OpCode.MakeClosure, GetConstructorThunk(constructor).Id, span);
    }

    private FunctionBuilder GetConstructorThunk(FunctionBuilder constructor)
    {
        if (_constructorThunks.TryGetValue(constructor, out FunctionBuilder? thunk))
            return thunk;

        TextSpan span = constructor.Body.Span;
        BlockStatementSyntax body = new(
            new SyntaxToken(SyntaxKind.OpenBraceToken, span.Start, string.Empty),
            [],
            new SyntaxToken(SyntaxKind.CloseBraceToken, span.Start, string.Empty));
        thunk = new FunctionBuilder(
            _functionBuilders.Count,
            $"{constructor.Name}$value",
            constructor.Parameters,
            body,
            constructor.Module,
            parameterTypeNames: constructor.ParameterTypeNames)
        {
            ThunkConstructor = constructor
        };
        thunk.ObserveReturnType(constructor.DeclaringClass!.Name);
        _functionBuilders.Add(thunk);
        _constructorThunks.Add(constructor, thunk);
        return thunk;
    }

    private void CompileConstructorThunkBody(FunctionBuilder thunk, FunctionBuilder constructor)
    {
        TextSpan span = thunk.Body.Span;
        Emit(OpCode.CreateObject, constructor.DeclaringClass!.Id, span);
        for (int index = 0; index < thunk.Parameters.Count; index++)
            Emit(OpCode.LoadLocal, index, span);
        _instructions.Add(new Instruction(
            OpCode.CallFlet,
            constructor.Id,
            thunk.Parameters.Count + 1,
            span,
            _currentModule.Source.SourceIndex));
        Emit(OpCode.Return, span);
    }

    /// <summary>The function type of a named constructor used as a value: <c>fun(Float, Float): Point</c>.</summary>
    private string InferConstructorValueType(ClassBuilder classBuilder, FunctionBuilder constructor)
    {
        if (constructor.Parameters.Any(parameter => parameter.Type is null || parameter.IsReference))
            return FletTypeFacts.Any;
        string[] parameterTypes = constructor.Parameters
            .Select(parameter => ResolveVisibleTypeName(constructor.Module, parameter.Type!.Name))
            .ToArray();
        return FletTypeFacts.MakeFunctionType(parameterTypes, classBuilder.Name);
    }
}
