using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Parsing;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

/// <summary>
/// <c>value.clone()</c>, <c>value.deepClone()</c> and the <c>clone</c> parameter modifier
/// (Docs/froglet/copy-control.md).
/// </summary>
/// <remarks>
/// <para>
/// A copy is ordinary bytecode the compiler writes, one helper function per copied type, made of instructions every
/// backend already runs: the virtual machine, typed IL, native C, the web build and FletVm need nothing of their own.
/// A class is copied by allocating an instance of its runtime class without running a constructor
/// (<c>CreateObject</c>) and initialising each field from the original (<c>GetObjectField</c>,
/// <c>InitializeObjectField</c>); the static type's helper dispatches on the runtime class with <c>TypeIs</c>, so a
/// <c>Boss</c> seen as an <c>Entite</c> is copied as a <c>Boss</c>. A List, a Map, a nullable value and a record are
/// copied by a helper written in Froglet (<see cref="CopySnippet"/>), typed with the copied type so that a typed
/// backend stores the copy as it stores the original.
/// </para>
/// <para>
/// A helper is made the first time a copy of its type is compiled, in the module that names the type, and compiled
/// with the program's other functions. Its spans are those of the first copy that asked for it: it has no source of
/// its own, so a debugger steps over it and a diagnostic in it (a compiler bug) points at that copy.
/// </para>
/// <para>
/// <c>deepClone</c> copies a tree: each helper takes the nesting depth and fails with <c>FLET2013</c> past
/// <see cref="DeepCloneMaxDepth"/> levels, so that a cycle stops with the same error on every backend.
/// </para>
/// </remarks>
internal sealed partial class BytecodeCompiler
{
    /// <summary>The deepest level <c>deepClone</c> enters, the root being level 0.</summary>
    internal const int DeepCloneMaxDepth = 1000;

    private const string CloneMember = "clone";
    private const string DeepCloneMember = "deepClone";
    private const string CopyCallIntrinsic = "__copy_call";

    private readonly Dictionary<(ModuleState Module, bool Deep, string Type), FunctionBuilder> _copyHelpers = [];
    private int _copyHelperCounter;

    /// <summary>The span every instruction and diagnostic of the helper being compiled takes, or null.</summary>
    private TextSpan? _syntheticSpan;

    // ---------------------------------------------------------------------------------------------------------
    // Call sites
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether <paramref name="call"/> is <c>x.clone()</c> or <c>x.deepClone()</c> compiled as a copy: a class that
    /// declares a method of that name keeps it (the customisation hook), and a receiver of unknown type keeps the
    /// ordinary member call.
    /// </summary>
    private bool IsCopyCall(CallExpressionSyntax call, out MemberAccessExpressionSyntax memberAccess, out bool deep)
    {
        memberAccess = null!;
        deep = false;
        if (call.Target is not MemberAccessExpressionSyntax target || call.Arguments.Count != 0 || target.IsSafe)
            return false;
        string name = target.NameToken.Text;
        if (name is not (CloneMember or DeepCloneMember))
            return false;
        if (TryGetQualifiedModuleMemberName(target, out _) || TryResolveTypeReceiver(target.Receiver, out _))
            return false;
        string receiverType = FletTypeFacts.GetNonNullableTypeName(InferExpressionType(target.Receiver));
        if (receiverType is FletTypeFacts.Any or FletTypeFacts.Never || receiverType.Length == 0)
            return false;
        if (TryResolveClass(StripRead(receiverType), out ClassBuilder? classBuilder) && classBuilder is not null &&
            FindMethods(classBuilder.Methods, name).Count > 0)
        {
            return false;
        }
        memberAccess = target;
        deep = name == DeepCloneMember;
        return true;
    }

    /// <summary>The type of a copy: the receiver's, a read-only view giving the collection it views.</summary>
    private string GetCopyResultType(string receiverType)
    {
        bool nullable = FletTypeFacts.IsNullableType(receiverType);
        string bare = FletTypeFacts.GetNonNullableTypeName(receiverType);
        if (FletTypeFacts.TryGetGenericArguments(bare, FletTypeFacts.ReadList, 1, out string[] element))
            bare = FletTypeFacts.MakeListType(element[0]);
        else if (FletTypeFacts.TryGetGenericArguments(bare, FletTypeFacts.ReadMap, 2, out string[] entry))
            bare = $"{FletTypeFacts.Map}<{entry[0]}, {entry[1]}>";
        return nullable ? bare + "?" : bare;
    }

    private bool TryInferCopyCallType(CallExpressionSyntax call, out string type)
    {
        type = FletTypeFacts.Any;
        if (_syntheticSpan is not null && call.Target is NameExpressionSyntax { IdentifierToken.Text: CopyCallIntrinsic } &&
            call.Arguments.Count >= 2)
        {
            type = InferExpressionType(call.Arguments[1]);
            return true;
        }
        if (!IsCopyCall(call, out MemberAccessExpressionSyntax memberAccess, out _))
            return false;
        type = GetCopyResultType(CopiedType(InferExpressionType(memberAccess.Receiver), deep: memberAccess.NameToken.Text == DeepCloneMember));
        return true;
    }

    /// <summary>Compiles <c>x.clone()</c> / <c>x.deepClone()</c> when <see cref="IsCopyCall"/> says it is one.</summary>
    private bool TryCompileCopyCall(CallExpressionSyntax call)
    {
        if (!IsCopyCall(call, out MemberAccessExpressionSyntax memberAccess, out bool deep))
            return false;
        string receiverType = InferExpressionType(memberAccess.Receiver);
        if (!deep && IsReadType(receiverType))
        {
            Report("FLET1627",
                $"clone() of the read-only view '{FletTypeFacts.GetNonNullableTypeName(receiverType)}' would hand out " +
                "its nested objects writable; deepClone() gives a copy you own.",
                memberAccess.NameToken.Span);
        }
        if (deep && _syntheticSpan is null)
            WarnAboutHotDeepClone(memberAccess.NameToken.Span);
        CompileExpression(memberAccess.Receiver);
        EmitCopy(_currentModule, CopiedType(receiverType, deep), deep, call.Span, memberAccess.NameToken.Span);
        return true;
    }

    /// <summary>
    /// The type a copy is made as: a deep copy owns everything it holds, so its views are dropped
    /// (<c>Read&lt;Entite&gt;</c> is copied as an <c>Entite</c>, <c>ReadList&lt;Read&lt;Arme&gt;&gt;</c> as a
    /// <c>List&lt;Arme&gt;</c>); a shallow copy keeps the element views.
    /// </summary>
    private static string CopiedType(string type, bool deep)
    {
        if (!deep)
            return StripRead(type);
        string erased = EraseReadViews(type);
        return erased.Replace("ReadList<", "List<", StringComparison.Ordinal)
            .Replace("ReadMap<", "Map<", StringComparison.Ordinal);
    }

    /// <summary><c>ref</c>, <c>clone</c> and <c>readonly</c> exclude each other, and the last two need a type.</summary>
    private void ValidateCopyModifiers(ParameterSyntax parameter)
    {
        SyntaxToken?[] modifiers = [parameter.RefKeyword, parameter.CloneKeyword, parameter.ReadonlyKeyword];
        if (modifiers.Count(modifier => modifier is not null) > 1)
        {
            Report("FLET1622",
                $"Parameter '{parameter.Identifier.Text}' takes one of 'ref', 'clone' and 'readonly': 'ref' lets the " +
                "function replace the caller's variable, 'clone' gives it its own copy, 'readonly' lets it only read.",
                parameter.Span);
            return;
        }
        if ((parameter.IsClone || parameter.IsReadonly) && parameter.Type is null)
        {
            Report("FLET1624",
                $"'{(parameter.IsClone ? "clone" : "readonly")}' needs the parameter's type: write " +
                $"'{(parameter.IsClone ? "clone" : "readonly")} {parameter.Identifier.Text}: Type'.",
                parameter.Span);
        }
    }

    /// <summary>The <c>clone</c> parameters of the function being entered take their own copy.</summary>
    private void EmitCloneParameterCopies(FunctionBuilder function, int parameterOffset)
    {
        for (int index = 0; index < function.Parameters.Count; index++)
        {
            ParameterSyntax parameter = function.Parameters[index];
            if (!parameter.IsClone || parameter.IsReference)
                continue;
            string? typeName = function.ParameterTypeNames[index];
            if (typeName is null)
                continue;
            if (TryClassifyCopy(_currentModule, typeName, deep: false, out CopyKind kind, out _) &&
                kind != CopyKind.Helper)
            {
                Report("FLET1624",
                    kind == CopyKind.StructValue
                        ? $"'clone' has no effect on '{typeName}': a struct is already copied into every call."
                        : $"'clone' has no effect on '{typeName}': the function cannot change the caller's value " +
                          "through it.",
                    parameter.CloneKeyword!.Span);
                continue;
            }
            int slot = index + parameterOffset;
            Emit(OpCode.LoadLocal, slot, parameter.Span);
            EmitCopy(_currentModule, typeName, deep: false, parameter.Span, parameter.CloneKeyword!.Span);
            Emit(OpCode.StoreLocal, slot, parameter.Span);
        }
    }

    /// <summary>
    /// The value on the stack, of static type <paramref name="type"/> named in <paramref name="module"/>, replaced by
    /// its copy. Reports FLET1623 for a type that has none.
    /// </summary>
    private void EmitCopy(ModuleState module, string type, bool deep, TextSpan span, TextSpan reportSpan)
    {
        if (!TryClassifyCopy(module, type, deep, out CopyKind kind, out string? refusal))
        {
            Report("FLET1623", refusal!, reportSpan);
            return;
        }
        switch (kind)
        {
            case CopyKind.Same:
                return;
            case CopyKind.StructValue:
                Emit(OpCode.CopyValue, span);
                return;
        }
        FunctionBuilder helper = GetCopyHelper(module, type, deep, span);
        if (deep)
            Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(0)), span);
        _instructions.Add(new Instruction(OpCode.CallFlet, helper.Id, deep ? 2 : 1, InstructionSpan(span),
            _currentModule.Source.SourceIndex));
    }

    // ---------------------------------------------------------------------------------------------------------
    // What a type's copy is
    // ---------------------------------------------------------------------------------------------------------

    private enum CopyKind
    {
        /// <summary>The value itself: a scalar, a String, an enum, a record with nothing to copy.</summary>
        Same,

        /// <summary>A struct, copied by <c>CopyValue</c> as assignment copies it.</summary>
        StructValue,

        /// <summary>A helper function.</summary>
        Helper
    }

    private bool TryClassifyCopy(ModuleState module, string type, bool deep, out CopyKind kind, out string? refusal)
    {
        kind = CopyKind.Same;
        refusal = null;
        ModuleState saved = _currentModule;
        SetCurrentModule(module);
        try
        {
            return ClassifyCopy(type, deep, [], out kind, out refusal);
        }
        finally
        {
            SetCurrentModule(saved);
        }
    }

    private bool ClassifyCopy(string type, bool deep, HashSet<string> visiting, out CopyKind kind, out string? refusal)
    {
        kind = CopyKind.Same;
        refusal = null;
        if (FletTypeFacts.IsNullableType(type))
        {
            string inner = FletTypeFacts.GetNonNullableTypeName(type);
            if (!ClassifyCopy(inner, deep, visiting, out CopyKind innerKind, out refusal))
                return false;
            kind = innerKind == CopyKind.Same ? CopyKind.Same : CopyKind.Helper;
            return true;
        }

        switch (type)
        {
            case FletTypeFacts.Int or FletTypeFacts.Float or FletTypeFacts.Bool or FletTypeFacts.String or
                FletTypeFacts.Null or FletTypeFacts.Void:
                return true;
            case FletTypeFacts.Any:
                refusal = deep
                    ? "deepClone needs the type of every value it copies; a value of type 'Any' has none. Give it a type."
                    : "clone needs the type of the value it copies; a value of type 'Any' has none. Give it a type.";
                return false;
        }
        if (FletTypeFacts.IsNumericType(type) || IsUnitOrScalarType(type))
            return true;

        if (FletTypeFacts.TryGetGenericArguments(type, FletTypeFacts.List, 1, out string[] listElement) ||
            FletTypeFacts.TryGetGenericArguments(type, FletTypeFacts.ReadList, 1, out listElement))
        {
            if (deep && !ClassifyCopy(listElement[0], deep: true, visiting, out _, out refusal))
                return false;
            kind = CopyKind.Helper;
            return true;
        }
        if (FletTypeFacts.TryGetGenericArguments(type, FletTypeFacts.Map, 2, out string[] mapEntry) ||
            FletTypeFacts.TryGetGenericArguments(type, FletTypeFacts.ReadMap, 2, out mapEntry))
        {
            if (deep && !ClassifyCopy(mapEntry[1], deep: true, visiting, out _, out refusal))
                return false;
            kind = CopyKind.Helper;
            return true;
        }
        if (type is FletTypeFacts.List or FletTypeFacts.Map)
        {
            if (deep)
            {
                refusal = $"deepClone needs the element type of a '{type}'; write it ('{type}<…>').";
                return false;
            }
            kind = CopyKind.Helper;
            return true;
        }

        if (TryResolveRecord(type, out RecordBuilder? record) && record is not null)
        {
            if (!deep)
                return true;
            if (record.TypeParameters.Count > 0)
            {
                refusal = $"deepClone of the generic record '{type}' is not supported yet.";
                return false;
            }
            if (!visiting.Add(type))
                return true;
            ModuleState saved = _currentModule;
            SetCurrentModule(record.Module);
            try
            {
                foreach (RecordFieldBuilder field in record.Fields)
                {
                    if (!ClassifyCopy(field.TypeName, deep: true, visiting, out CopyKind fieldKind, out refusal))
                    {
                        refusal = $"Field '{field.Name}' of record '{record.Name}': {refusal}";
                        return false;
                    }
                    if (fieldKind != CopyKind.Same)
                        kind = CopyKind.Helper;
                }
            }
            finally
            {
                SetCurrentModule(saved);
                visiting.Remove(type);
            }
            return true;
        }

        if (TryResolveClass(type, out ClassBuilder? classBuilder) && classBuilder is not null)
        {
            if (classBuilder.IsStruct && !deep)
            {
                kind = CopyKind.StructValue;
                return true;
            }
            if (deep && visiting.Add("class:" + type))
            {
                try
                {
                    foreach (ClassBuilder concrete in ConcreteCopyTargets(classBuilder))
                    {
                        foreach (FieldBuilder field in concrete.Fields.Values)
                        {
                            ModuleState saved = _currentModule;
                            SetCurrentModule(field.DeclaringType.Module);
                            try
                            {
                                if (!ClassifyCopy(field.StaticTypeName, deep: true, visiting, out _, out refusal))
                                {
                                    refusal = $"Field '{field.Name}' of class '{concrete.Name}': {refusal}";
                                    return false;
                                }
                            }
                            finally
                            {
                                SetCurrentModule(saved);
                            }
                        }
                    }
                }
                finally
                {
                    visiting.Remove("class:" + type);
                }
            }
            kind = CopyKind.Helper;
            return true;
        }

        if (_currentModule.Enums.TryGetValue(type, out _) || TryResolveNewtype(type, out _))
            return true;

        refusal = $"'{type}' has no {(deep ? "deepClone" : "clone")}: only classes, structs, records, List and Map " +
            "values are copied.";
        return false;
    }

    private static bool IsUnitOrScalarType(string type) =>
        type is "Duration" or "Angle" or "Length" or "LengthUnit" or "Vec2" or "Vec3" or "Vec4" or "Color" or "Quat";

    /// <summary>
    /// The classes an instance of static type <paramref name="classBuilder"/> may be at run time, the most derived
    /// first, abstract classes and interfaces left out.
    /// </summary>
    private List<ClassBuilder> ConcreteCopyTargets(ClassBuilder classBuilder) =>
        _classBuilders
            .Where(candidate => !candidate.IsInterface && !candidate.IsAbstract && IsCopySubtype(candidate, classBuilder))
            .OrderByDescending(ClassDepth)
            .ToList();

    private static bool IsCopySubtype(ClassBuilder candidate, ClassBuilder target)
    {
        for (ClassBuilder? current = candidate; current is not null; current = current.BaseClass)
        {
            if (ReferenceEquals(current, target) || current.Interfaces.Any(item => ImplementsInterface(item, target)))
                return true;
        }
        return false;

        static bool ImplementsInterface(ClassBuilder interfaceType, ClassBuilder target) =>
            ReferenceEquals(interfaceType, target) || interfaceType.Interfaces.Any(item => ImplementsInterface(item, target));
    }

    private static int ClassDepth(ClassBuilder classBuilder)
    {
        int depth = 0;
        for (ClassBuilder? current = classBuilder.BaseClass; current is not null; current = current.BaseClass)
            depth++;
        return depth;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------

    private FunctionBuilder GetCopyHelper(ModuleState module, string type, bool deep, TextSpan span)
    {
        if (_copyHelpers.TryGetValue((module, deep, type), out FunctionBuilder? existing))
            return existing;

        TextSpan helperSpan = ReferenceEquals(module, _currentModule) ? span : ModuleAnchorSpan(module);
        string name = $"$copy:{(deep ? "deep" : "clone")}:{_copyHelperCounter++}:{type}";
        ModuleState saved = _currentModule;
        SetCurrentModule(module);
        try
        {
            FunctionBuilder helper;
            if (TryResolveClass(FletTypeFacts.GetNonNullableTypeName(type), out ClassBuilder? classBuilder) &&
                classBuilder is not null && !FletTypeFacts.IsNullableType(type))
            {
                helper = CreateRawCopyHelper(name, module, classBuilder, deep, helperSpan);
            }
            else
            {
                helper = CreateSnippetCopyHelper(name, module, type, deep, helperSpan);
            }
            _copyHelpers[(module, deep, type)] = helper;
            _functionBuilders.Add(helper);
            return helper;
        }
        finally
        {
            SetCurrentModule(saved);
        }
    }

    /// <summary>A span inside <paramref name="module"/>'s own text, for a helper first asked for from another module.</summary>
    private static TextSpan ModuleAnchorSpan(ModuleState module) =>
        new(0, Math.Min(1, module.Source.SyntaxTree.Text.Length));

    private FunctionBuilder CreateRawCopyHelper(
        string name,
        ModuleState module,
        ClassBuilder classBuilder,
        bool deep,
        TextSpan span)
    {
        List<ParameterSyntax> parameters = [SyntheticParameter("value", span)];
        List<string?> parameterTypes = [classBuilder.Name];
        if (deep)
        {
            parameters.Add(SyntheticParameter("depth", span));
            parameterTypes.Add(FletTypeFacts.Int);
        }
        FunctionBuilder helper = new(
            _functionBuilders.Count,
            name,
            parameters,
            EmptyBlock(span),
            module,
            parameterTypeNames: parameterTypes)
        {
            SyntheticSpan = span
        };
        helper.CopyBody = () => EmitClassCopyBody(helper, classBuilder, deep, span);
        helper.ObserveReturnType(classBuilder.Name);
        return helper;
    }

    /// <summary>
    /// A class's copy: to the copier of the runtime class, tested from the most derived; a struct or a class nothing
    /// derives from is copied in place.
    /// </summary>
    private void EmitClassCopyBody(FunctionBuilder helper, ClassBuilder staticClass, bool deep, TextSpan span)
    {
        if (deep)
            EmitDepthCheck(span);
        List<ClassBuilder> targets = staticClass.IsStruct ? [staticClass] : ConcreteCopyTargets(staticClass);
        if (targets.Count == 1 && ReferenceEquals(targets[0], staticClass))
        {
            EmitExactCopy(staticClass, deep, span);
            Emit(OpCode.Return, span);
            return;
        }

        foreach (ClassBuilder target in targets)
        {
            Emit(OpCode.LoadLocal, 0, span);
            Emit(OpCode.TypeIs, AddConstant(FletValue.FromString(EncodeRuntimeTypeName(target.Module, target.Name))),
                span);
            int next = EmitJump(OpCode.JumpIfFalse, span);
            Emit(OpCode.LoadLocal, 0, span);
            if (!ReferenceEquals(target, staticClass))
                Emit(OpCode.CastType,
                    AddConstant(FletValue.FromString(EncodeRuntimeTypeName(target.Module, target.Name))), span);
            FunctionBuilder exact = GetExactCopier(target, deep, span);
            if (deep)
                Emit(OpCode.LoadLocal, 1, span);
            _instructions.Add(new Instruction(OpCode.CallFlet, exact.Id, deep ? 2 : 1, span,
                _currentModule.Source.SourceIndex));
            Emit(OpCode.Return, span);
            PatchJump(next, _instructions.Count);
        }
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromString("FLET2013")), span);
        Emit(OpCode.LoadConstant,
            AddConstant(FletValue.FromString($"{(deep ? "deepClone" : "clone")}: no class of the program to copy " +
                $"this '{staticClass.Name}' as.")), span);
        Emit(OpCode.CreateError, 2, span);
        Emit(OpCode.Throw, span);
    }

    /// <summary>The copier of instances whose runtime class is exactly <paramref name="classBuilder"/>.</summary>
    private FunctionBuilder GetExactCopier(ClassBuilder classBuilder, bool deep, TextSpan span)
    {
        string key = "exact:" + classBuilder.Name;
        if (_copyHelpers.TryGetValue((classBuilder.Module, deep, key), out FunctionBuilder? existing))
            return existing;
        TextSpan helperSpan = ReferenceEquals(classBuilder.Module, _currentModule) ? span : classBuilder.NameSpan;
        List<ParameterSyntax> parameters = [SyntheticParameter("value", helperSpan)];
        List<string?> parameterTypes = [classBuilder.Name];
        if (deep)
        {
            parameters.Add(SyntheticParameter("depth", helperSpan));
            parameterTypes.Add(FletTypeFacts.Int);
        }
        FunctionBuilder helper = new(
            _functionBuilders.Count,
            $"$copy:{(deep ? "deep" : "clone")}:{_copyHelperCounter++}:{classBuilder.Name}!",
            parameters,
            EmptyBlock(helperSpan),
            classBuilder.Module,
            parameterTypeNames: parameterTypes)
        {
            SyntheticSpan = helperSpan
        };
        helper.CopyBody = () =>
        {
            EmitExactCopy(classBuilder, deep, helperSpan);
            Emit(OpCode.Return, helperSpan);
        };
        helper.ObserveReturnType(classBuilder.Name);
        _copyHelpers[(classBuilder.Module, deep, key)] = helper;
        _functionBuilders.Add(helper);
        return helper;
    }

    /// <summary>
    /// Allocates an instance of <paramref name="classBuilder"/> without running a constructor and initialises each
    /// field from local 0, deep-copying it from local 1's depth when <paramref name="deep"/>. Leaves the copy on the
    /// stack.
    /// </summary>
    private void EmitExactCopy(ClassBuilder classBuilder, bool deep, TextSpan span)
    {
        Emit(OpCode.CreateObject, classBuilder.Id, span);
        foreach (FieldBuilder field in classBuilder.Fields.Values.OrderBy(field => field.Slot))
        {
            Emit(OpCode.Duplicate, span);
            Emit(OpCode.LoadLocal, 0, span);
            _instructions.Add(new Instruction(OpCode.GetObjectField, field.Slot, classBuilder.Id, span,
                _currentModule.Source.SourceIndex));
            string fieldType = field.StaticTypeName;
            if (deep && TryClassifyCopy(field.DeclaringType.Module, fieldType, deep: true, out CopyKind kind, out _) &&
                kind != CopyKind.Same)
            {
                FunctionBuilder fieldHelper = GetCopyHelper(field.DeclaringType.Module, fieldType, deep: true, span);
                Emit(OpCode.LoadLocal, 1, span);
                Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(1)), span);
                Emit(OpCode.Add, span);
                _instructions.Add(new Instruction(OpCode.CallFlet, fieldHelper.Id, 2, span,
                    _currentModule.Source.SourceIndex));
            }
            else
            {
                EmitCopyIfStruct(fieldType, span);
            }
            _instructions.Add(new Instruction(OpCode.InitializeObjectField, field.Slot, classBuilder.Id, span,
                _currentModule.Source.SourceIndex));
            Emit(OpCode.Pop, span);
        }
    }

    private void EmitDepthCheck(TextSpan span)
    {
        Emit(OpCode.LoadLocal, 1, span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromInteger(DeepCloneMaxDepth)), span);
        Emit(OpCode.Greater, span);
        int shallowEnough = EmitJump(OpCode.JumpIfFalse, span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromString("FLET2013")), span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.FromString(DepthMessage)), span);
        Emit(OpCode.CreateError, 2, span);
        Emit(OpCode.Throw, span);
        PatchJump(shallowEnough, _instructions.Count);
    }

    private static readonly string DepthMessage =
        $"deepClone: the value is nested deeper than {DeepCloneMaxDepth} levels; is there a cycle?";

    // ---------------------------------------------------------------------------------------------------------
    // Helpers written in Froglet
    // ---------------------------------------------------------------------------------------------------------

    private FunctionBuilder CreateSnippetCopyHelper(string name, ModuleState module, string type, bool deep,
        TextSpan span)
    {
        string resultType = GetCopyResultType(type);
        string signature = deep
            ? $"fun __copy(value: {type}, depth: Int): {resultType}"
            : $"fun __copy(value: {type}): {resultType}";
        FunctionDeclarationSyntax declaration = ParseCopySnippet(signature + " { }");
        FunctionBuilder helper = new(
            _functionBuilders.Count,
            name,
            declaration.Parameters,
            EmptyBlock(span),
            module,
            declaration.ReturnType)
        {
            SyntheticSpan = span
        };
        helper.CopyBody = () =>
        {
            string body = CopySnippet(type, deep, span);
            FunctionDeclarationSyntax full = ParseCopySnippet(signature + " {\n" + body + "\n}");
            CompileBlockStatement(full.Body!);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), span);
            Emit(OpCode.Return, span);
        };
        return helper;
    }

    private static FunctionDeclarationSyntax ParseCopySnippet(string text)
    {
        SyntaxTree tree = SyntaxTree.Parse(text, "<copy>");
        return tree.Root.Statements.OfType<FunctionDeclarationSyntax>().Single();
    }

    /// <summary>The body of a helper copying a nullable value, a List, a Map or a record.</summary>
    private string CopySnippet(string type, bool deep, TextSpan span)
    {
        StringBuilder body = new();
        if (deep)
        {
            body.Append(CultureInfo.InvariantCulture,
                $"if (depth > {DeepCloneMaxDepth}) {{ throw Error(\"FLET2013\", \"{DepthMessage}\"); }}\n");
        }
        // Only objects and records count as a level: a List or a Map passes its own depth to its elements, so a
        // chain of N objects held in lists is N levels deep, as it is held in fields.
        bool isRecord = TryResolveRecord(type, out _);
        string depthArgument = deep ? (isRecord ? ", depth + 1" : ", depth") : string.Empty;
        if (FletTypeFacts.IsNullableType(type))
        {
            string inner = FletTypeFacts.GetNonNullableTypeName(type);
            body.Append("if (value == null) { return null; }\n");
            body.Append("return ").Append(CopyExpression(inner, "value", deep, deep ? ", depth" : string.Empty, span))
                .Append(";\n");
            return body.ToString();
        }
        if (FletTypeFacts.TryGetGenericArguments(type, FletTypeFacts.List, 1, out string[] element) ||
            FletTypeFacts.TryGetGenericArguments(type, FletTypeFacts.ReadList, 1, out element) ||
            type == FletTypeFacts.List)
        {
            // A loop, not value[:]: the web build has no slices, and the copy keeps the element type either way.
            string elementType = element.Length == 1 ? element[0] : FletTypeFacts.Any;
            body.Append(CultureInfo.InvariantCulture, $"{FletTypeFacts.MakeListType(elementType)} copy = [];\n");
            body.Append("for (item in value) { copy.add(")
                .Append(deep && NeedsCopy(elementType, deep: true)
                    ? CopyExpression(elementType, "item", deep, depthArgument, span)
                    : "item")
                .Append("); }\n");
            body.Append("return copy;\n");
            return body.ToString();
        }
        if (FletTypeFacts.TryGetGenericArguments(type, FletTypeFacts.Map, 2, out string[] entry) ||
            FletTypeFacts.TryGetGenericArguments(type, FletTypeFacts.ReadMap, 2, out entry))
        {
            body.Append(CultureInfo.InvariantCulture, $"{FletTypeFacts.Map}<{entry[0]}, {entry[1]}> copy = {{}};\n");
            body.Append("for (key, item in value) { copy[key] = ")
                .Append(deep ? CopyExpression(entry[1], "item", deep, depthArgument, span) : "item").Append("; }\n");
            body.Append("return copy;\n");
            return body.ToString();
        }
        if (type == FletTypeFacts.Map)
        {
            body.Append("Map copy = {};\nfor (key, item in value) { copy[key] = item; }\nreturn copy;\n");
            return body.ToString();
        }
        if (TryResolveRecord(type, out RecordBuilder? record) && record is not null)
        {
            List<string> updates = [];
            foreach (RecordFieldBuilder field in record.Fields)
            {
                if (deep && NeedsCopy(field.TypeName, deep: true))
                    updates.Add($"{field.Name}: {CopyExpression(field.TypeName, "value." + field.Name, deep, depthArgument, span)}");
            }
            body.Append(updates.Count == 0
                ? "return value;\n"
                : $"return value with {{ {string.Join(", ", updates)} }};\n");
            return body.ToString();
        }
        body.Append("return value;\n");
        return body.ToString();
    }

    private bool NeedsCopy(string type, bool deep) =>
        TryClassifyCopy(_currentModule, type, deep, out CopyKind kind, out _) && kind != CopyKind.Same;

    /// <summary>Froglet text copying <paramref name="expression"/> of static type <paramref name="type"/>.</summary>
    private string CopyExpression(string type, string expression, bool deep, string depthArgument, TextSpan span)
    {
        if (!TryClassifyCopy(_currentModule, type, deep, out CopyKind kind, out _) || kind == CopyKind.Same)
            return expression;
        if (kind == CopyKind.StructValue)
            return expression;
        FunctionBuilder helper = GetCopyHelper(_currentModule, type, deep, span);
        return $"{CopyCallIntrinsic}({helper.Id}, {expression}{depthArgument})";
    }

    /// <summary>
    /// <c>__copy_call(id, value[, depth])</c>, which only a copy helper's own text writes: a call of helper
    /// <c>id</c>, which no name of the module could reach (it may belong to another module).
    /// </summary>
    private bool TryCompileCopyIntrinsic(CallExpressionSyntax call)
    {
        if (_syntheticSpan is null || call.Target is not NameExpressionSyntax { IdentifierToken.Text: CopyCallIntrinsic } ||
            call.Arguments.Count < 2 || call.Arguments[0] is not LiteralExpressionSyntax { Value: var idValue })
        {
            return false;
        }
        int id = Convert.ToInt32(idValue, CultureInfo.InvariantCulture);
        for (int index = 1; index < call.Arguments.Count; index++)
            CompileExpression(call.Arguments[index]);
        _instructions.Add(new Instruction(OpCode.CallFlet, id, call.Arguments.Count - 1, InstructionSpan(call.Span),
            _currentModule.Source.SourceIndex));
        return true;
    }

    private static ParameterSyntax SyntheticParameter(string name, TextSpan span) =>
        new(new SyntaxToken(SyntaxKind.IdentifierToken, span.Start, name));

    private static BlockStatementSyntax EmptyBlock(TextSpan span) =>
        new(new SyntaxToken(SyntaxKind.OpenBraceToken, span.Start, "{"), [],
            new SyntaxToken(SyntaxKind.CloseBraceToken, Math.Max(span.Start, span.End - 1), "}"));

    /// <summary>Gives every instruction a helper emitted the span of the copy that asked for it.</summary>
    private void StampSyntheticSpans(int start, TextSpan span)
    {
        for (int index = start; index < _instructions.Count; index++)
            _instructions[index] = _instructions[index] with { Span = span };
    }
}
