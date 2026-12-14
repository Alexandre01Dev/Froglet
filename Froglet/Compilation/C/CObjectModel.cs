using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// What the native backend knows about a unit's classes, structs and function values: their C layouts, the
/// method selectors dispatch goes through, which captured variables are cells of which type, and which kinds
/// of cell can be on a reference cycle. One per unit, shared by every function the unit emits.
/// </summary>
/// <remarks>
/// <para>
/// A class instance is a pooled, counted cell whose fields are laid out by their declared types, base class
/// first; a struct is a C value struct, copied by C's own assignment; a function value is a closure cell over
/// capture cells. The decisions behind each are in <c>froglet-rt.h</c>, next to the layouts.
/// </para>
/// <para>
/// <b>Which cells can be on a cycle</b> is decided from the type graph, once, here. A heap cycle needs a
/// mutable link — a record's fields only ever point at values older than the record — so a type can be on one
/// only when it belongs to a strongly connected component of the graph that contains a mutable edge: a class
/// field, a list element, or a capture cell. <c>Any</c> reaches every reference type the unit has. Every
/// other cell is acyclic for good, which is what lets the release fast path skip the collector for it.
/// </para>
/// </remarks>
internal sealed partial class CObjectModel
{
    private readonly BytecodeModule _module;
    private readonly IReadOnlyDictionary<int, TypedFunction> _functions;
    private readonly Dictionary<(string Name, int Arity, string Signature), int> _selectors = [];
    private readonly List<HashSet<int>> _selectorFunctions = [];
    private readonly Dictionary<string, string> _signatures = new(StringComparer.Ordinal);
    private readonly HashSet<int> _usedClasses = [];
    private readonly HashSet<int> _boxedStructs = [];
    private readonly HashSet<int> _usedClassSets = [];
    private readonly HashSet<int> _usedLambdas = [];
    private readonly Dictionary<(int Function, int Slot), string> _cellTypes = [];
    private readonly Dictionary<(int Function, int Capture), (int Function, int Slot)> _captureOwners = [];
    private readonly HashSet<string> _cyclicTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<int, int> _structReceivers = [];

    internal CObjectModel(BytecodeModule module, FletLoweredModule lowered,
        IReadOnlyDictionary<int, TypedFunction> functions)
    {
        _module = module;
        _functions = functions;
        foreach (FletClass definition in module.Classes)
        {
            if (!definition.IsStruct)
                continue;
            foreach (FletMethod method in definition.Methods)
            {
                if (method.FunctionId >= 0)
                    _structReceivers[method.FunctionId] = definition.Id;
            }
            foreach (FletConstructor constructor in definition.Constructors)
                _structReceivers[constructor.FunctionId] = definition.Id;
        }

        ResolveCaptures(lowered);
        AssumeCellTypes();
        ComputeCyclicTypes();
        ComputeEscapes(lowered);
    }

    // ---------------------------------------------------------------------------------------------------
    // Names
    // ---------------------------------------------------------------------------------------------------

    internal static string ClassDefinitionName(int classId) => $"flet_class_{classId}";

    internal static string ClassCellName(int classId) => $"flet_class_{classId}_cell";

    internal static string ClassSetName(int classId) => $"flet_class_set_{classId}";

    internal static string StructValueName(int classId) => $"flet_struct_{classId}_value";

    /// <summary>A boxed struct's cell: the object header, then the value struct.</summary>
    internal static string BoxedStructCellName(int classId) => $"flet_struct_{classId}_cell";

    /// <summary>The class id a struct value's C name names, or -1.</summary>
    internal static int StructIdOfValueName(string? cType) =>
        cType is not null && cType.StartsWith("flet_struct_", StringComparison.Ordinal) &&
        cType.EndsWith("_value", StringComparison.Ordinal) &&
        int.TryParse(cType["flet_struct_".Length..^"_value".Length], out int classId)
            ? classId
            : -1;

    /// <summary>
    /// Whether a value of this type is held boxed wherever a dynamic value goes — a nullable slot, a list, a map,
    /// a class field — while locals hold it unboxed: an enum held as a tagged struct, as its boxed cell, or a
    /// struct of scalars, as an object cell of its class (BoxedStructCellName). Either is what the virtual
    /// machine holds there.
    /// </summary>
    internal static bool IsBoxedValue(BytecodeModule module, string? typeName)
    {
        if (string.IsNullOrEmpty(typeName) || typeName.EndsWith('?'))
            return false;
        if (CValueModel.TryGetSumLayout(module, typeName) is not null)
            return CValueModel.TryGetBoxedEnum(module, typeName) >= 0;
        return TryResolveClass(module, typeName) is { IsStruct: true } definition &&
            TryGetStructFieldTypes(module, definition) is not null && !HasValueHooks(definition);
    }

    /// <summary>
    /// A struct declaring `equals`, `hashCode` or `toString`: the hooks take the struct by pointer, which a boxed
    /// cell does not offer yet, so such a struct is not boxed.
    /// </summary>
    internal static bool HasValueHooks(FletClass definition) =>
        definition.FindMethod("equals") is not null || definition.FindMethod("hashCode") is not null ||
        definition.FindMethod("toString") is not null;

    /// <summary>A struct boxed into a dynamic value somewhere in the unit: its cell, class and box functions.</summary>
    internal void UseBoxedStruct(int classId)
    {
        UseClass(classId);
        _boxedStructs.Add(classId);
    }

    internal static string FieldName(int fieldIndex) => $"f{fieldIndex}";

    internal static string FunctionDefinitionName(int functionId) => $"flet_function_{functionId}";

    internal static string InvokeName(int functionId) => $"flet_invoke_{functionId}";

    internal static string TypedEntryName(int functionId) => $"flet_typed_{functionId}";

    /// <summary>
    /// The C types of a function signature's parameters and result, when every one is a scalar the runtime
    /// holds natively or a counted value: what a typed entry and a typed call through it use. Null otherwise.
    /// </summary>
    internal static (string[] Parameters, string Result)? TryGetTypedSignature(BytecodeModule module, string signature)
    {
        if (!FletTypeFacts.TryGetFunctionType(signature, out string[] parameters, out string result))
            return null;
        string? CType(string name)
        {
            if (CValueModel.TryGetByValueRecord(module, IlValueType.FromDynamic(name)) >= 0)
                return null;
            string? cType = CValueModel.TryGetCType(module, IlValueType.FromDynamic(name));
            return cType is "int64_t" or "double" or "bool" or "FrogletValue" ? cType : null;
        }
        string[] types = new string[parameters.Length];
        for (int index = 0; index < parameters.Length; index++)
        {
            if (CType(parameters[index]) is not { } parameterType)
                return null;
            types[index] = parameterType;
        }
        return CType(result) is { } resultType ? (types, resultType) : null;
    }

    internal static string CellName(int slot) => $"c{slot}";

    internal static string UpvalueName(int capture) => $"u{capture}";

    internal BytecodeModule Module => _module;

    // ---------------------------------------------------------------------------------------------------
    // Classes and structs
    // ---------------------------------------------------------------------------------------------------

    /// <summary>The class or struct a written type names, ignoring a trailing '?' and erased type arguments.</summary>
    internal static FletClass? TryResolveClass(BytecodeModule module, string? typeName) =>
        string.IsNullOrEmpty(typeName) ? null
            : CModuleMemo.For(module).Classes.GetOrAdd(typeName, name => TryResolveClassCore(module, name));

    private static FletClass? TryResolveClassCore(BytecodeModule module, string? typeName)
    {
        if (string.IsNullOrEmpty(typeName))
            return null;
        string name = typeName.EndsWith('?') ? typeName[..^1] : typeName;
        foreach (FletClass definition in module.Classes)
        {
            if (string.Equals(definition.Name, name, StringComparison.Ordinal))
                return definition;
        }

        int generic = name.IndexOf('<');
        if (generic > 0 && !FletTypeFacts.IsFunctionType(name))
        {
            string bare = name[..generic];
            foreach (FletClass definition in module.Classes)
            {
                if (string.Equals(definition.Name, bare, StringComparison.Ordinal))
                    return definition;
            }
        }

        // A class written through a module alias — `sqlite.Database` after `include sqlite as sqlite` — is the
        // class whose own name is the last segment and which the compiler made assignable to that spelling; a
        // base class or an interface it lists has another last segment, so it cannot be mistaken for it.
        int dot = name.LastIndexOf('.');
        if (dot > 0 && dot < name.Length - 1 && !FletTypeFacts.IsFunctionType(name))
        {
            string last = name[(dot + 1)..];
            foreach (FletClass definition in module.Classes)
            {
                if (string.Equals(definition.Name, last, StringComparison.Ordinal) &&
                    definition.IsAssignableTo(name))
                    return definition;
            }
        }
        return null;
    }

    /// <summary>
    /// The C type of a struct's fields when every one is a scalar the runtime holds natively, or null. Only
    /// such structs are C value structs today: a struct holding a reference would need its copies counted,
    /// which C's assignment does not do.
    /// </summary>
    internal static string[]? TryGetStructFieldTypes(BytecodeModule module, FletClass definition)
    {
        if (!definition.IsStruct || definition.IsAbstract || definition.IsInterface)
            return null;
        string[] types = new string[definition.Fields.Count];
        for (int index = 0; index < types.Length; index++)
        {
            FletField field = definition.Fields[index];
            string? scalar = CValueModel.TryGetDynamicScalarType(module, field.RuntimeTypeName ?? field.TypeName);
            if (scalar is not ("int64_t" or "double" or "bool"))
                return null;
            types[index] = scalar;
        }
        return types;
    }

    /// <summary>The C type of a class field: a scalar it holds natively, a struct value, or a counted value.</summary>
    internal static string? TryGetClassFieldCType(BytecodeModule module, FletField field)
    {
        string? contract = field.RuntimeTypeName ?? field.TypeName;
        string? scalar = CValueModel.TryGetDynamicScalarType(module, contract);
        if (scalar is "int64_t" or "double" or "bool")
            return scalar;
        if (TryResolveClass(module, contract) is { IsStruct: true } structDefinition)
        {
            // A nullable struct is null or its boxed cell (IsBoxedValue); a struct is held inline.
            if (contract!.EndsWith('?'))
                return IsBoxedValue(module, contract[..^1]) ? "FrogletValue" : null;
            return TryGetStructFieldTypes(module, structDefinition) is null
                ? null
                : StructValueName(structDefinition.Id);
        }
        // An enum a local holds as a tagged struct is kept in a field as its boxed cell, as the VM keeps it.
        if (IsBoxedValue(module, contract))
            return "FrogletValue";
        return string.IsNullOrEmpty(contract) || IsRepresentableReference(module, contract)
            ? "FrogletValue"
            : null;
    }

    /// <summary>
    /// Whether a counted value of this written type is one the native runtime can hold: a class, a function, a
    /// record, a list it lays out, or Any — each of which is a FrogletValue inside a unit.
    /// </summary>
    internal static bool IsRepresentableReference(BytecodeModule module, string typeName) =>
        CValueModel.TryGetCType(module, IlValueType.FromDynamic(typeName)) == "FrogletValue";

    /// <summary>The classes a value of a static class type can be: the class and every class assignable to it.</summary>
    internal IReadOnlyList<FletClass> ConcreteClassesOf(FletClass target)
    {
        // A struct has no subclass: a value of it boxed is an object of its own class (IsBoxedValue).
        if (target.IsStruct)
            return IsBoxedValue(_module, target.Name) ? [target] : [];
        List<FletClass> classes = [];
        foreach (FletClass candidate in _module.Classes)
        {
            if (candidate.IsInterface || candidate.IsAbstract || candidate.IsStruct)
                continue;
            if (candidate.Id == target.Id || candidate.IsAssignableTo(target.Name))
                classes.Add(candidate);
        }
        return classes;
    }

    /// <summary>The classes whose instances satisfy a field access on <paramref name="classId"/>'s fields.</summary>
    internal IReadOnlyList<FletClass> CompatibleClasses(int classId)
    {
        List<FletClass> classes = [];
        foreach (FletClass candidate in _module.Classes)
        {
            if (!candidate.IsInterface && !candidate.IsAbstract && !candidate.IsStruct &&
                candidate.IsCompatibleWithClassId(classId))
                classes.Add(candidate);
        }
        return classes;
    }

    internal void UseClass(int classId)
    {
        if (_usedClasses.Add(classId))
        {
            // A class's cells may hold struct values of other classes, and its set may name subclasses.
            foreach (FletField field in _module.Classes[classId].Fields)
            {
                if (TryResolveClass(_module, field.RuntimeTypeName ?? field.TypeName) is { IsStruct: true } nested)
                    UseClass(nested.Id);
            }
        }
    }

    /// <summary>Registers the set of classes assignable to a class or interface, for a check against it.</summary>
    internal string UseClassSet(FletClass target)
    {
        _usedClassSets.Add(target.Id);
        foreach (FletClass member in ConcreteClassesOf(target))
        {
            if (member.IsStruct)
                UseBoxedStruct(member.Id);
            else
                UseClass(member.Id);
        }
        return ClassSetName(target.Id);
    }

    /// <summary>The struct class whose `this` a function receives by pointer — a struct's methods and init.</summary>
    internal int StructReceiverOf(int functionId) =>
        _structReceivers.TryGetValue(functionId, out int classId) ? classId : -1;

    /// <summary>
    /// The method table slot of a name called with a number of arguments and a C signature. Classes may declare
    /// methods of one name with different arities or C signatures, which one pointer type cannot call: each has
    /// a slot of its own, holding only the <paramref name="functions"/> of its callers, and a class whose method
    /// of that name is not among them has no entry there.
    /// </summary>
    internal int Selector(string methodName, int arity, string signature, IEnumerable<int> functions)
    {
        (string, int, string) key = (methodName, arity, signature);
        if (!_selectors.TryGetValue(key, out int selector))
        {
            selector = _selectors.Count;
            _selectors[key] = selector;
            _selectorFunctions.Add([]);
        }
        _selectorFunctions[selector].UnionWith(functions);
        return selector;
    }

    // ---------------------------------------------------------------------------------------------------
    // Function values and capture cells
    // ---------------------------------------------------------------------------------------------------

    /// <summary>The interned C name of a function signature's text, for function contracts.</summary>
    internal string Signature(string text)
    {
        text = FletTypeFacts.CallbackIdentity(text);
        if (!_signatures.TryGetValue(text, out string? name))
        {
            name = $"flet_signature_{_signatures.Count}";
            _signatures[text] = name;
        }
        return name;
    }

    /// <summary>The function type the virtual machine compares a function contract against, as its text.</summary>
    internal static string SignatureText(FletFunction function)
    {
        // A function with a ref parameter satisfies no function contract (IsFunctionValueAssignableTo); a text
        // no contract can spell keeps it that way.
        if (function.Parameters.Any(parameter => parameter.IsReference))
            return $"<ref function {function.Name}>";
        return FletTypeFacts.MakeFunctionType(
            function.Parameters.Select(parameter => parameter.RuntimeTypeName ?? parameter.TypeName ?? FletTypeFacts.Any),
            function.RuntimeReturnTypeName ?? function.ReturnTypeName ?? FletTypeFacts.Any);
    }

    internal void UseLambda(int functionId)
    {
        _usedLambdas.Add(functionId);
        Signature(SignatureText(_module.Functions[functionId]));
    }

    /// <summary>The variable a closure's capture refers to: the function that owns the cell and its slot.</summary>
    /// <summary>The owner a captured global's cell is named by: no function, and so no typed cell.</summary>
    internal const int GlobalCellOwner = -1;

    internal (int Function, int Slot)? CaptureOwner(int functionId, int capture) =>
        _captureOwners.TryGetValue((functionId, capture), out (int Function, int Slot) owner) ? owner : null;

    /// <summary>The C scalar a captured variable's cell holds, or null for a cell holding any value.</summary>
    internal string? CellType(int functionId, int slot) =>
        _cellTypes.TryGetValue((functionId, slot), out string? cType) ? cType : null;

    /// <summary>
    /// The pairs a previous emission found a store of another type into: the cell holds any value from now on.
    /// Returns whether anything changed, which sends the unit round again.
    /// </summary>
    internal bool DropCellTypes(IEnumerable<(int Function, int Slot)> cells)
    {
        bool changed = false;
        foreach ((int Function, int Slot) cell in cells)
            changed |= _cellTypes.Remove(cell);
        if (changed)
            ComputeCyclicTypes();
        return changed;
    }

    /// <summary>Whether any capture cell of the unit holds an arbitrary value, which makes closures cyclic.</summary>
    internal bool HasDynamicCells
    {
        get
        {
            if (TypedBytecodeLowerer.GetCapturedGlobalSlots(_module).Count > 0)
                return true;
            foreach ((int functionId, TypedFunction typed) in _functions)
            {
                foreach (int slot in typed.Function.CapturedLocals)
                {
                    if (CellType(functionId, slot) is null)
                        return true;
                }
            }
            return false;
        }
    }

    private void ResolveCaptures(FletLoweredModule lowered)
    {
        // Every MakeClosure names the function whose frame its captures come from: the one it sits in. A
        // capture of an upvalue goes one closure further out, to whatever that one captured.
        Dictionary<int, int> creator = [];
        _ = lowered;
        foreach ((int functionId, TypedFunction typed) in _functions)
        {
            // The typed function's own extent: a program's top-level code has a function id of its own that
            // the lowered module's table does not.
            for (int index = typed.Function.EntryPoint; index < typed.EndPoint; index++)
            {
                Instruction instruction = _module.Instructions[index];
                if (instruction.OpCode == OpCode.MakeClosure && (uint)instruction.Operand < (uint)_module.Functions.Count)
                    creator.TryAdd(instruction.Operand, functionId);
            }
        }

        bool progress = true;
        while (progress)
        {
            progress = false;
            foreach ((int lambda, int outer) in creator)
            {
                IReadOnlyList<FletCapture> captures = _module.Functions[lambda].Captures;
                for (int capture = 0; capture < captures.Count; capture++)
                {
                    if (_captureOwners.ContainsKey((lambda, capture)))
                        continue;
                    (int, int)? owner = captures[capture].Source switch
                    {
                        FletCaptureSource.Local => (outer, captures[capture].Slot),
                        // A global a closure captures lives in a cell of its own (FletCCompiler.RenderGlobals),
                        // which holds any value: the owner -1 has no typed cells.
                        FletCaptureSource.Global => (GlobalCellOwner, captures[capture].Slot),
                        FletCaptureSource.Upvalue => CaptureOwner(outer, captures[capture].Slot),
                        _ => null
                    };
                    if (owner is { } resolved)
                    {
                        _captureOwners[(lambda, capture)] = resolved;
                        progress = true;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The optimistic first guess for each captured variable: the scalar its function's own stores give it,
    /// when every one of them agrees and the variable is assigned before anything can read it. A later store
    /// of another type, found while emitting, drops the guess and the unit is emitted again.
    /// </summary>
    private void AssumeCellTypes()
    {
        foreach ((int functionId, TypedFunction typed) in _functions)
        {
            FletFunction function = typed.Function;
            foreach (int slot in function.CapturedLocals)
            {
                string? agreed = slot < typed.ParameterTypes.Length
                    ? ScalarCType(typed.ParameterTypes[slot])
                    : null;
                bool conflict = false;
                bool sawStore = slot < typed.ParameterTypes.Length;
                for (int index = function.EntryPoint; index < typed.EndPoint; index++)
                {
                    Instruction instruction = _module.Instructions[index];
                    if (instruction.OpCode != OpCode.StoreLocal || instruction.Operand != slot)
                        continue;
                    if (typed.States[index - function.EntryPoint] is not { Stack.Count: > 0 } state)
                        continue;
                    string? stored = ScalarCType(state.Stack[^1]);
                    if (stored is null || (sawStore && agreed != stored))
                        conflict = true;
                    agreed ??= stored;
                    sawStore = true;
                }
                if (!conflict && agreed is not null && IsAssignedBeforeUse(typed, slot))
                    _cellTypes[(functionId, slot)] = agreed;
            }
        }
    }

    private string? ScalarCType(IlValueType type)
    {
        string? cType = CValueModel.TryGetCType(_module, type);
        return cType is "int64_t" or "double" or "bool" ? cType : null;
    }

    /// <summary>
    /// Whether every read of a captured slot — a load, a capture, a reference — comes after a store on every
    /// path from the entry. A cell created at entry holds null on the virtual machine; a typed cell cannot, so
    /// the guess is only made where the null is never observable.
    /// </summary>
    private bool IsAssignedBeforeUse(TypedFunction typed, int slot)
    {
        FletFunction function = typed.Function;
        if (slot < function.ParameterCount)
            return true;
        int length = typed.EndPoint - function.EntryPoint;
        bool?[] assignedIn = new bool?[length];
        Stack<(int Index, bool Assigned)> pending = new();
        pending.Push((function.EntryPoint, false));
        while (pending.Count > 0)
        {
            (int index, bool assigned) = pending.Pop();
            while (index < typed.EndPoint)
            {
                int offset = index - function.EntryPoint;
                if (typed.States[offset] is null)
                    break;
                if (assignedIn[offset] is { } known && (known == assigned || !known))
                    break;
                assignedIn[offset] = assigned;
                Instruction instruction = _module.Instructions[index];
                switch (instruction.OpCode)
                {
                    case OpCode.StoreLocal when instruction.Operand == slot:
                        assigned = true;
                        break;
                    case OpCode.LoadLocal or OpCode.CreateLocalReference when instruction.Operand == slot:
                        if (!assigned)
                            return false;
                        break;
                    case OpCode.MakeClosure:
                    {
                        IReadOnlyList<FletCapture> captures = _module.Functions[instruction.Operand].Captures;
                        if (!assigned && captures.Any(capture =>
                                capture.Source == FletCaptureSource.Local && capture.Slot == slot))
                            return false;
                        break;
                    }
                }
                if (instruction.OpCode == OpCode.Jump)
                {
                    index = instruction.Operand;
                    continue;
                }
                if (instruction.OpCode == OpCode.JumpIfFalse)
                    pending.Push((instruction.Operand, assigned));
                if (instruction.OpCode is OpCode.Return or OpCode.Halt or OpCode.Throw)
                    break;
                index++;
            }
        }
        return true;
    }

    // ---------------------------------------------------------------------------------------------------
    // Which cells can be on a reference cycle
    // ---------------------------------------------------------------------------------------------------

    private const string AnyNode = "Any";
    private const string FunctionNode = "fun";

    /// <summary>Whether a cell of this written type can be on a reference cycle.</summary>
    internal bool IsCyclicType(string? typeName)
    {
        if (typeName is null || TypeNode(typeName) is not { } node)
            return false;
        if (_typeEdges.ContainsKey(node))
            return _cyclicTypes.Contains(node);
        // A list or a map no field, element or payload names is not in the graph. Only Any can lead back to
        // it, so it is on a cycle exactly when what it holds can reach Any: the edge out of it is mutable.
        return ContainedTypes(node).Any(ReachesAny);
    }

    /// <summary>
    /// Whether a value of this written type can be, or lead through fields, elements and captures to, an
    /// instance of a class — Any can, once the module declares one.
    /// </summary>
    /// <summary>Whether a class extends Error: its instances can be thrown, and caught as Errors.</summary>
    internal static bool IsErrorClass(FletClass definition) =>
        !definition.IsStruct && !definition.IsInterface && definition.IsAssignableTo(FletTypeFacts.Error);

    /// <summary>Where an error class keeps its `code` or `message` field, as a C offset; 0 for any other class.</summary>
    private string ErrorFieldOffset(FletClass definition, string fieldName)
    {
        if (!IsErrorClass(definition))
            return "0";
        for (int field = 0; field < definition.Fields.Count; field++)
        {
            if (definition.Fields[field].Name == fieldName &&
                TryGetClassFieldCType(_module, definition.Fields[field]) == "FrogletValue")
                return $"(uint16_t)offsetof({ClassCellName(definition.Id)}, {FieldName(field)})";
        }
        return "0";
    }

    /// <summary>
    /// Whether displaying a value statically of this type always reaches an instance without a `toString`
    /// hook: a non-nullable class none of whose concrete classes has one.
    /// </summary>
    internal bool DisplayAlwaysNeedsIdentity(string? typeName) =>
        typeName is not null && !typeName.EndsWith('?') &&
        TryResolveClass(_module, typeName) is { IsStruct: false } definition &&
        ConcreteClassesOf(definition).All(member =>
            member.FindMethod("toString") is not { FunctionId: >= 0, IsAbstract: false });

    internal bool CanHoldObject(string? typeName)
    {
        if (typeName is null || !_module.Classes.Any(definition => !definition.IsStruct && !definition.IsInterface))
            return false;
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> pending = new(Targets(typeName));
        while (pending.Count > 0)
        {
            string node = pending.Pop();
            if (node == AnyNode || node.StartsWith("class:", StringComparison.Ordinal))
                return true;
            if (!seen.Add(node))
                continue;
            IEnumerable<string> next = _typeEdges.TryGetValue(node, out List<(string Target, bool Mutable)>? edges)
                ? edges.Select(edge => edge.Target)
                : ContainedTypes(node).SelectMany(Targets);
            foreach (string target in next)
                pending.Push(target);
        }
        return false;
    }

    /// <summary>The element type a list node holds, or the key and value types a map node holds.</summary>
    private static IEnumerable<string> ContainedTypes(string node)
    {
        if (node.StartsWith("list:", StringComparison.Ordinal))
        {
            yield return node["list:".Length..];
            yield break;
        }
        if (node.StartsWith(CollectionPrefix, StringComparison.Ordinal))
        {
            // Set, Deque, PriorityQueue, the sorted and persistent collections and SlotMap: what they hold.
            string collection = node[CollectionPrefix.Length..];
            if (FletTypeFacts.TryGetElementCollectionType(collection, out _, out string element))
                yield return element;
            else if (FletTypeFacts.TryGetKeyedCollectionType(collection, out _, out string keyed, out string held))
            {
                yield return keyed;
                yield return held;
            }
            yield break;
        }
        if (!node.StartsWith("map:", StringComparison.Ordinal))
            yield break;
        string name = node["map:".Length..];
        if (FletTypeFacts.TryGetMapTypes(name, out string key, out string value))
        {
            yield return key;
            yield return value;
        }
        else
        {
            // The gradual Map: keys and values of any kind.
            yield return FletTypeFacts.Any;
        }
    }

    /// <summary>Whether a value of this written type can lead, through fields, elements and captures, to Any.</summary>
    private bool ReachesAny(string typeName)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> pending = new(Targets(typeName));
        while (pending.Count > 0)
        {
            string node = pending.Pop();
            if (node == AnyNode)
                return true;
            if (!seen.Add(node))
                continue;
            IEnumerable<string> next = _typeEdges.TryGetValue(node, out List<(string Target, bool Mutable)>? edges)
                ? edges.Select(edge => edge.Target)
                : ContainedTypes(node).SelectMany(Targets);
            foreach (string target in next)
                pending.Push(target);
        }
        return false;
    }

    internal bool IsCyclicClass(int classId) => _cyclicTypes.Contains(ClassNode(classId));

    internal bool IsCyclicRecord(int recordId) => _cyclicTypes.Contains(RecordNode(recordId));

    /// <summary>Whether a boxed enum of this enum can be on a cycle: a payload that can reach back through a class
    /// field, a list or a cell.</summary>
    internal bool IsCyclicEnum(int enumId) => _cyclicTypes.Contains(EnumNode(enumId));

    private static string EnumNode(int enumId) => $"enum:{enumId}";

    /// <summary>Whether a closure over these cells can be on a cycle: when one of its cells holds any value.</summary>
    internal bool IsCyclicClosure(int lambdaId)
    {
        for (int capture = 0; capture < _module.Functions[lambdaId].Captures.Count; capture++)
        {
            if (CaptureOwner(lambdaId, capture) is not { } owner || CellType(owner.Function, owner.Slot) is null)
                return _cyclicTypes.Contains(FunctionNode);
        }
        return false;
    }

    private Dictionary<string, List<(string Target, bool Mutable)>> _typeEdges = new(StringComparer.Ordinal);

    /// <summary>Whether a value of this written type can lead, through fields, elements and captures, to a list.</summary>
    internal bool CanReachList(string? typeName)
    {
        if (typeName is null)
            return false;
        if (typeName.EndsWith('?'))
            typeName = typeName[..^1];
        if (typeName == FletTypeFacts.Any || FletTypeFacts.TryGetListElementType(typeName, out _))
            return true;
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> pending = new(Targets(typeName));
        while (pending.Count > 0)
        {
            string node = pending.Pop();
            if (!seen.Add(node))
                continue;
            if (node == AnyNode || node.StartsWith("list:", StringComparison.Ordinal))
                return true;
            // A map nothing else names is not in the graph: what it holds is.
            IEnumerable<string> next = _typeEdges.TryGetValue(node, out List<(string Target, bool Mutable)>? edges)
                ? edges.Select(edge => edge.Target)
                : ContainedTypes(node).SelectMany(Targets);
            foreach (string target in next)
                pending.Push(target);
        }
        return false;
    }

    private static string ClassNode(int classId) => $"class:{classId}";

    private static string RecordNode(int recordId) => $"record:{recordId}";

    private static string ListNode(string element) => $"list:{element}";

    /// <summary>The graph node a written type's cells are, or null for a type whose values hold no reference.</summary>
    private string? TypeNode(string typeName)
    {
        string name = typeName.EndsWith('?') ? typeName[..^1] : typeName;
        if (name == FletTypeFacts.Any)
            return AnyNode;
        if (FletTypeFacts.IsFunctionType(name))
            return FunctionNode;
        if (TryResolveClass(_module, name) is { } definition)
            return definition.IsStruct ? null : ClassNode(definition.Id);
        if (CValueModel.TryResolveRecordId(_module, name, out int recordId))
            return RecordNode(recordId);
        string enumName = FletTypeFacts.TryGetResultTypes(name, out _, out _) ? FletTypeFacts.Result : name;
        foreach (FletEnumDefinition enumDefinition in _module.Enums)
        {
            if (string.Equals(enumDefinition.Name, enumName, StringComparison.Ordinal))
                return EnumNode(enumDefinition.Id);
        }
        if (FletTypeFacts.TryGetListElementType(name, out string element))
            return ListNode(element);
        if (name == FletTypeFacts.Map || FletTypeFacts.TryGetMapTypes(name, out _, out _))
            return MapNode(name);
        if (FletTypeFacts.IsElementCollectionType(name) || FletTypeFacts.TryGetKeyedCollectionType(name, out _, out _, out _))
            return CollectionPrefix + name;
        return null;
    }

    private static string MapNode(string typeName) => $"map:{typeName}";

    /// <summary>The graph node of a collection beside List and Map: <c>coll:Deque&lt;Node&gt;</c>.</summary>
    private const string CollectionPrefix = "coll:";

    /// <summary>
    /// Whether an element of a collection node can be replaced after the collection is made: every mutable one,
    /// and not a persistent one, which is fixed when built — as a record's fields are.
    /// </summary>
    private static bool IsMutableContainer(string node) =>
        !node.StartsWith(CollectionPrefix, StringComparison.Ordinal) ||
        !(FletTypeFacts.TryGetElementCollectionType(node[CollectionPrefix.Length..], out string name, out _) ||
          FletTypeFacts.TryGetKeyedCollectionType(node[CollectionPrefix.Length..], out name, out _, out _)) ||
        !FletTypeFacts.IsPersistentCollectionName(name);

    private readonly Dictionary<string, CValueModel.CollectionLayout> _usedCollections = new(StringComparer.Ordinal);

    /// <summary>Records a collection layout a check table names, so its definitions are emitted and declared early.</summary>
    internal void UseCollection(CValueModel.CollectionLayout layout) => _usedCollections.TryAdd(layout.TypeName, layout);

    /// <summary>The collection layouts the unit's check tables name.</summary>
    internal IReadOnlyCollection<CValueModel.CollectionLayout> UsedCollections => _usedCollections.Values;

    private readonly Dictionary<string, CValueModel.ListElement> _checkedLists = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CValueModel.MapLayout> _checkedMaps = new(StringComparer.Ordinal);

    /// <summary>A typed List a record field's check names (List&lt;String&gt;): its definition is emitted and declared early.</summary>
    internal void UseCheckedList(CValueModel.ListElement element) => _checkedLists.TryAdd(element.DefinitionName, element);

    /// <summary>A typed Map a record field's check names (Map&lt;String, Int&gt;): its definition is emitted and declared early.</summary>
    internal void UseCheckedMap(CValueModel.MapLayout layout) => _checkedMaps.TryAdd(layout.DefinitionName, layout);

    private readonly SortedSet<int> _checkedEnums = [];

    /// <summary>An enum a record field's check names: its variant table is emitted and declared early.</summary>
    internal void UseCheckedEnum(int enumId) => _checkedEnums.Add(enumId);

    internal IReadOnlyCollection<int> CheckedEnums => _checkedEnums;

    internal IReadOnlyCollection<CValueModel.ListElement> CheckedLists => _checkedLists.Values;

    internal IReadOnlyCollection<CValueModel.MapLayout> CheckedMaps => _checkedMaps.Values;

    private void ComputeCyclicTypes()
    {
        // Nodes and edges. An edge is mutable when the link it stands for can be written after its holder is
        // made: a class field, a list element, a capture cell. A static type that is a class or an interface
        // stands for every class assignable to it, and Any for every node.
        Dictionary<string, List<(string Target, bool Mutable)>> edges = new(StringComparer.Ordinal);
        HashSet<string> nodes = new(StringComparer.Ordinal) { AnyNode, FunctionNode };
        void AddNode(string node)
        {
            if (nodes.Add(node))
                edges.TryAdd(node, []);
        }
        edges[AnyNode] = [];
        edges[FunctionNode] = [];

        foreach (FletClass definition in _module.Classes)
        {
            if (!definition.IsStruct)
                AddNode(ClassNode(definition.Id));
        }
        for (int recordId = 0; recordId < _module.Records.Count; recordId++)
            AddNode(RecordNode(recordId));
        foreach (FletEnumDefinition definition in _module.Enums)
            AddNode(EnumNode(definition.Id));

        List<(string From, string TypeName, bool Mutable)> pending = [];
        foreach (FletClass definition in _module.Classes)
        {
            if (definition.IsStruct || definition.IsInterface)
                continue;
            foreach (FletField field in definition.Fields)
                pending.Add((ClassNode(definition.Id), field.RuntimeTypeName ?? field.TypeName ?? FletTypeFacts.Any, true));
        }
        for (int recordId = 0; recordId < _module.Records.Count; recordId++)
        {
            foreach (FletRecordFieldDefinition field in _module.Records[recordId].Fields)
                pending.Add((RecordNode(recordId), field.RuntimeTypeName ?? field.TypeName, false));
        }
        // An enum's payloads, like a record's fields, are fixed when it is made: immutable edges.
        foreach (FletEnumDefinition definition in _module.Enums)
        {
            foreach (FletEnumVariantDefinition variant in definition.Variants)
            {
                IReadOnlyList<string> payloads = variant.RuntimePayloadTypes ?? variant.PayloadTypes;
                foreach (string payload in payloads)
                    pending.Add((EnumNode(definition.Id), payload, false));
            }
        }
        if (HasDynamicCells)
            pending.Add((FunctionNode, FletTypeFacts.Any, true));

        // Lists are discovered from the types that mention them, so they are expanded as they appear.
        for (int index = 0; index < pending.Count; index++)
        {
            (string from, string typeName, bool mutable) = pending[index];
            foreach (string target in Targets(typeName))
            {
                if ((target.StartsWith("list:", StringComparison.Ordinal) ||
                     target.StartsWith("map:", StringComparison.Ordinal) ||
                     target.StartsWith(CollectionPrefix, StringComparison.Ordinal)) && !nodes.Contains(target))
                {
                    AddNode(target);
                    // An element, a key and a value can all be replaced after the container is made, except in
                    // a persistent collection, whose elements are fixed when it is built.
                    foreach (string contained in ContainedTypes(target))
                        pending.Add((target, contained, IsMutableContainer(target)));
                }
                edges[from].Add((target, mutable));
            }
        }

        foreach (string node in nodes)
        {
            if (node != AnyNode)
                edges[AnyNode].Add((node, false));
        }

        _typeEdges = edges;
        _cyclicTypes.Clear();
        foreach (List<string> component in StronglyConnectedComponents(nodes, edges))
        {
            HashSet<string> members = new(component, StringComparer.Ordinal);
            bool cyclic = component.Any(node => edges[node].Any(edge => edge.Mutable && members.Contains(edge.Target)));
            if (cyclic)
                _cyclicTypes.UnionWith(component);
        }
    }

    /// <summary>The nodes a value of a written type can be: a class stands for its subclasses too.</summary>
    private IEnumerable<string> Targets(string typeName)
    {
        string name = typeName.EndsWith('?') ? typeName[..^1] : typeName;
        if (name == FletTypeFacts.Any)
        {
            yield return AnyNode;
            yield break;
        }
        if (TryResolveClass(_module, name) is { } definition)
        {
            if (definition.IsStruct)
            {
                // A struct is held by value: what it holds is what its holder holds.
                foreach (FletField field in definition.Fields)
                {
                    foreach (string target in Targets(field.RuntimeTypeName ?? field.TypeName ?? FletTypeFacts.Any))
                        yield return target;
                }
                yield break;
            }
            foreach (FletClass member in ConcreteClassesOf(definition))
                yield return ClassNode(member.Id);
            yield break;
        }
        if (TypeNode(name) is { } node)
            yield return node;
    }

    private static List<List<string>> StronglyConnectedComponents(
        HashSet<string> nodes, Dictionary<string, List<(string Target, bool Mutable)>> edges)
    {
        // Tarjan's algorithm, iteratively.
        Dictionary<string, int> indexOf = new(StringComparer.Ordinal);
        Dictionary<string, int> low = new(StringComparer.Ordinal);
        HashSet<string> onStack = new(StringComparer.Ordinal);
        Stack<string> stack = new();
        List<List<string>> components = [];
        int counter = 0;
        foreach (string root in nodes.Order(StringComparer.Ordinal))
        {
            if (indexOf.ContainsKey(root))
                continue;
            Stack<(string Node, int Edge)> work = new();
            work.Push((root, 0));
            indexOf[root] = low[root] = counter++;
            stack.Push(root);
            onStack.Add(root);
            while (work.Count > 0)
            {
                (string node, int edge) = work.Pop();
                List<(string Target, bool Mutable)> outgoing = edges[node];
                if (edge < outgoing.Count)
                {
                    work.Push((node, edge + 1));
                    string target = outgoing[edge].Target;
                    if (!indexOf.TryGetValue(target, out int targetIndex))
                    {
                        indexOf[target] = low[target] = counter++;
                        stack.Push(target);
                        onStack.Add(target);
                        work.Push((target, 0));
                    }
                    else if (onStack.Contains(target))
                    {
                        low[node] = Math.Min(low[node], targetIndex);
                    }
                    continue;
                }

                if (low[node] == indexOf[node])
                {
                    List<string> component = [];
                    string member;
                    do
                    {
                        member = stack.Pop();
                        onStack.Remove(member);
                        component.Add(member);
                    } while (member != node);
                    components.Add(component);
                }
                if (work.Count > 0)
                {
                    string parent = work.Peek().Node;
                    low[parent] = Math.Min(low[parent], low[node]);
                }
            }
        }
        return components;
    }

    // ---------------------------------------------------------------------------------------------------
    // Rendering
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// What has to come before the record tables and the prototypes: struct value types, class cell types,
    /// tentative class definitions, the class sets contracts point at, and the interned signatures.
    /// </summary>
    internal string RenderDeclarations()
    {
        StringBuilder builder = new();
        // Struct values first, in an order where a struct used as another's field is declared before it.
        foreach (int classId in _usedClasses.Order().Where(id => _module.Classes[id].IsStruct))
        {
            FletClass definition = _module.Classes[classId];
            string[] types = TryGetStructFieldTypes(_module, definition)!;
            builder.Append("typedef struct ").Append(StructValueName(classId)).AppendLine(" {");
            for (int field = 0; field < types.Length; field++)
                builder.Append("    ").Append(types[field]).Append(' ').Append(FieldName(field)).AppendLine(";");
            if (types.Length == 0)
                builder.AppendLine("    uint8_t empty;");
            builder.Append("} ").Append(StructValueName(classId)).AppendLine(";");
        }

        foreach (int classId in _usedClasses.Order().Where(id => !_module.Classes[id].IsStruct))
        {
            FletClass definition = _module.Classes[classId];
            builder.Append("typedef struct ").Append(ClassCellName(classId)).AppendLine(" {");
            builder.AppendLine("    FrogletObject header;");
            for (int field = 0; field < definition.Fields.Count; field++)
            {
                builder.Append("    ").Append(TryGetClassFieldCType(_module, definition.Fields[field]))
                    .Append(' ').Append(FieldName(field)).AppendLine(";");
            }
            builder.Append("} ").Append(ClassCellName(classId)).AppendLine(";");
            builder.Append("FROGLET_MAYBE_UNUSED static const FrogletClassDef ").Append(ClassDefinitionName(classId)).AppendLine(";");
        }

        foreach (int classId in _boxedStructs.Order())
            RenderBoxedStruct(classId, builder);

        foreach (int classId in _usedClassSets.Order())
        {
            IReadOnlyList<FletClass> members = ConcreteClassesOf(_module.Classes[classId]);
            builder.Append("FROGLET_MAYBE_UNUSED static const FrogletClassDef *const ").Append(ClassSetName(classId))
                .Append("_members[] = { ");
            builder.Append(members.Count == 0 ? "NULL" : string.Join(", ", members.Select(member => "&" + ClassDefinitionName(member.Id))));
            builder.AppendLine(" };");
            builder.Append("FROGLET_MAYBE_UNUSED static const FrogletClassSet ").Append(ClassSetName(classId))
                .Append(" = { ").Append(members.Count).Append(", ").Append(ClassSetName(classId)).AppendLine("_members };");
        }

        foreach ((string text, string name) in _signatures.OrderBy(entry => entry.Value, StringComparer.Ordinal))
        {
            builder.Append("FROGLET_MAYBE_UNUSED static const char ").Append(name).Append("[] = \"")
                .Append(text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal))
                .AppendLine("\";");
        }
        foreach (int lambda in _usedLambdas.Order())
            builder.Append("static const FrogletFunctionDef ").Append(FunctionDefinitionName(lambda)).AppendLine(";");

        return builder.Length == 0 ? string.Empty : builder.AppendLine().ToString();
    }

    /// <summary>
    /// A struct boxed into a dynamic value: an object cell of its class holding its value struct, the value
    /// struct's layout as a typed record's (which equality, hashing and display read, as the virtual machine
    /// compares, hashes and displays a struct by its fields), and the functions that box a value and unbox one,
    /// the latter checking the class as the virtual machine's contract does.
    /// </summary>
    private void RenderBoxedStruct(int classId, StringBuilder builder)
    {
        FletClass definition = _module.Classes[classId];
        string[] types = TryGetStructFieldTypes(_module, definition)!;
        string value = StructValueName(classId);
        string cell = BoxedStructCellName(classId);
        string klass = ClassDefinitionName(classId);
        builder.Append("typedef struct ").Append(cell).Append(" { FrogletObject header; ").Append(value)
            .Append(" value; } ").Append(cell).AppendLine(";");
        builder.Append("FROGLET_MAYBE_UNUSED static const FrogletClassDef ").Append(klass).AppendLine(";");
        builder.Append("static const FrogletFieldSlot ").Append(klass).Append("_slots[] = { ");
        builder.Append(types.Length == 0
            ? "{ 0, 0, NULL }"
            : string.Join(", ", types.Select((type, field) =>
                $"{{ (uint16_t)(sizeof(FrogletRecordHeader) + offsetof({value}, {FieldName(field)})), " +
                $"{CValueModel.SlotKind(type)}, NULL }}")));
        builder.AppendLine(" };");
        builder.Append("static const FrogletRecordDef ").Append(klass).Append("_layout = { \"").Append(definition.Name)
            .Append("\", ").Append(types.Length).Append(", NULL, (uint16_t)(sizeof(FrogletRecordHeader) + sizeof(")
            .Append(value).Append(")), ").Append(klass).AppendLine("_slots };");
        builder.Append("FROGLET_MAYBE_UNUSED static inline FrogletValue ").Append(value)
            .Append("_box(").Append(value).AppendLine(" value, FrogletStatus *status) {");
        builder.Append("    FrogletValue boxed = froglet_object_new(&").Append(klass).AppendLine(", status);");
        builder.AppendLine("    if (boxed.kind == FROGLET_OBJECT)");
        builder.Append("        ((").Append(cell).AppendLine(" *)boxed.payload.reference)->value = value;");
        builder.AppendLine("    return boxed;");
        builder.AppendLine("}");
        builder.Append("FROGLET_MAYBE_UNUSED static inline ").Append(value).Append(' ').Append(value)
            .AppendLine("_unbox(FrogletValue value, FrogletStatus *status) {");
        builder.Append("    if (froglet_is_object_of(value, &").Append(klass).AppendLine("))");
        builder.Append("        return ((const ").Append(cell).AppendLine(" *)value.payload.reference)->value;");
        builder.Append("    froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Expected a value of type '")
            .Append(definition.Name).AppendLine("'.\");");
        builder.Append("    ").Append(value).AppendLine(" empty = { 0 };");
        builder.AppendLine("    return empty;");
        builder.AppendLine("}");
    }

    /// <summary>
    /// What has to come after the prototypes: method tables and class definitions, which name methods, and
    /// each function value's entry for unknown calls with its definition.
    /// </summary>
    internal bool TryRenderTables(Func<int, string?> functionName, CValueModel.CheckRegistry checks,
        out string? tables, out FletCFallbackReason? reason)
    {
        tables = null;
        reason = null;
        StringBuilder builder = new();
        (int Slot, string Name)[] selectors = _selectors.OrderBy(entry => entry.Value)
            .Select(entry => (entry.Value, entry.Key.Name)).ToArray();
        foreach (int classId in _usedClasses.Order().Where(id => !_module.Classes[id].IsStruct))
        {
            FletClass definition = _module.Classes[classId];
            string name = ClassDefinitionName(classId);
            List<int> references = [];
            for (int field = 0; field < definition.Fields.Count; field++)
            {
                if (TryGetClassFieldCType(_module, definition.Fields[field]) == "FrogletValue")
                    references.Add(field);
            }

            builder.Append("FROGLET_MAYBE_UNUSED static const uint16_t ").Append(name).Append("_references[] = { ");
            builder.Append(references.Count == 0
                ? "0"
                : string.Join(", ", references.Select(field =>
                    $"(uint16_t)offsetof({ClassCellName(classId)}, {FieldName(field)})")));
            builder.AppendLine(" };");

            builder.Append("FROGLET_MAYBE_UNUSED static const FrogletMethod ").Append(name).Append("_methods[] = { ");
            if (selectors.Length == 0)
            {
                builder.Append("NULL");
            }
            else
            {
                builder.Append(string.Join(", ", selectors.Select(selector =>
                {
                    FletMethod? method = definition.FindMethod(selector.Name);
                    return method is { IsAbstract: false, FunctionId: >= 0 } &&
                           _selectorFunctions[selector.Slot].Contains(method.FunctionId) &&
                           functionName(method.FunctionId) is { } target
                        ? $"(FrogletMethod){target}"
                        : "NULL";
                })));
            }
            builder.AppendLine(" };");

            // The `equals` hook, as the virtual machine finds it: by name, on the class or a base.
            string hook = "NULL";
            if (definition.FindMethod("equals") is { FunctionId: >= 0, IsAbstract: false } equals)
            {
                if (functionName(equals.FunctionId) is not { } equalsName ||
                    !_functions.TryGetValue(equals.FunctionId, out TypedFunction? equalsTyped) ||
                    equalsTyped.ParameterTypes.Length != 2 ||
                    CValueModel.TryGetCType(_module, equalsTyped.ParameterTypes[0]) != "FrogletValue" ||
                    CValueModel.TryGetCType(_module, equalsTyped.ParameterTypes[1]) != "FrogletValue" ||
                    CValueModel.TryGetCType(_module, equalsTyped.ReturnType) != "bool")
                {
                    reason = new FletCFallbackReason("FLETC1511",
                        $"The `equals` hook of '{definition.Name}' is not `fun equals(other: {definition.Name}): Bool`.");
                    return false;
                }
                hook = $"{name}_equals";
                builder.Append("static bool ").Append(hook)
                    .AppendLine("(FrogletValue self, FrogletValue other, FrogletStatus *status) {");
                builder.Append("    if (!froglet_enter_equals(self, \"Value method '").Append(definition.Name)
                    .AppendLine(".equals' called itself recursively.\", status))");
                builder.AppendLine("        return false;");
                builder.Append("    bool result = ").Append(equalsName).AppendLine("(self, other, status);");
                builder.AppendLine("    froglet_leave_equals(self);");
                builder.AppendLine("    return result;");
                builder.AppendLine("}");
            }

            // The `toString` hook, which displaying an instance runs, found the same way.
            string display = "NULL";
            if (definition.FindMethod("toString") is { FunctionId: >= 0, IsAbstract: false } toString)
            {
                if (functionName(toString.FunctionId) is not { } toStringName ||
                    !_functions.TryGetValue(toString.FunctionId, out TypedFunction? toStringTyped) ||
                    toStringTyped.ParameterTypes.Length != 1 ||
                    CValueModel.TryGetCType(_module, toStringTyped.ParameterTypes[0]) != "FrogletValue" ||
                    CValueModel.TryGetCType(_module, toStringTyped.ReturnType) != "FrogletValue")
                {
                    reason = new FletCFallbackReason("FLETC1511",
                        $"The `toString` hook of '{definition.Name}' is not `fun toString(): String`.");
                    return false;
                }
                display = $"{name}_to_string";
                builder.Append("static FrogletValue ").Append(display)
                    .AppendLine("(FrogletValue self, FrogletStatus *status) {");
                builder.Append("    if (!froglet_enter_to_string(self, \"Value method '").Append(definition.Name)
                    .AppendLine(".toString' called itself recursively.\", status))");
                builder.AppendLine("        return froglet_null();");
                builder.Append("    FrogletValue result = ").Append(toStringName).AppendLine("(self, status);");
                builder.AppendLine("    froglet_leave_to_string(self);");
                builder.AppendLine("    return result;");
                builder.AppendLine("}");
            }

            // native-strings-maps: the `hashCode` hook, which a map of keys of any kind runs.
            string hashHook = RenderHashCodeHook(definition, name, functionName, builder);

            // A unit may reach a class only through `this`, whose checks it does not repeat (IsThisOf), so the
            // definition may end up referenced by nothing but the forward declaration.
            builder.Append("FROGLET_MAYBE_UNUSED static const FrogletClassDef ").Append(name).Append(" = { \"")
                .Append(definition.Name).Append("\", (uint16_t)sizeof(").Append(ClassCellName(classId)).Append("), ")
                .Append(references.Count).Append(", ").Append(IsCyclicClass(classId) ? "true" : "false").Append(", ")
                .Append(name).Append("_references, ").Append(name).Append("_methods, ").Append(hook).Append(", ")
                .Append(display).Append(", ").Append(ErrorFieldOffset(definition, "code")).Append(", ")
                .Append(ErrorFieldOffset(definition, "message")).Append(", ").Append(hashHook).AppendLine(", NULL, 0 };");
        }

        // A boxed struct's class: no counted field, no method a dynamic call reaches, no hook (IsBoxedValue);
        // its value struct, where its cell holds it, compared, hashed and displayed by its layout.
        foreach (int classId in _boxedStructs.Order())
        {
            string name = ClassDefinitionName(classId);
            string cell = BoxedStructCellName(classId);
            builder.Append("FROGLET_MAYBE_UNUSED static const uint16_t ").Append(name).AppendLine("_references[] = { 0 };");
            builder.Append("FROGLET_MAYBE_UNUSED static const FrogletMethod ").Append(name).Append("_methods[] = { ")
                .Append(selectors.Length == 0 ? "NULL" : string.Join(", ", selectors.Select(_ => "NULL"))).AppendLine(" };");
            builder.Append("FROGLET_MAYBE_UNUSED static const FrogletClassDef ").Append(name).Append(" = { \"")
                .Append(_module.Classes[classId].Name).Append("\", (uint16_t)sizeof(").Append(cell).Append("), 0, false, ")
                .Append(name).Append("_references, ").Append(name).Append("_methods, NULL, NULL, 0, 0, NULL, &")
                .Append(name).Append("_layout, (uint16_t)offsetof(").Append(cell).AppendLine(", value) };");
        }

        foreach (int lambda in _usedLambdas.Order())
        {
            if (!TryRenderInvoke(lambda, functionName, checks, builder, out reason))
                return false;
        }

        tables = builder.Length == 0 ? string.Empty : builder.AppendLine().ToString();
        return true;
    }

    /// <summary>
    /// The entry an unknown call goes through: the arguments checked against the parameters' contracts as the
    /// virtual machine checks them on entering a frame (FLET2005), read as the parameters' C types, the typed
    /// function called with the closure's cells, and its result boxed.
    /// </summary>
    private bool TryRenderInvoke(int lambda, Func<int, string?> functionName, CValueModel.CheckRegistry checks,
        StringBuilder builder, out FletCFallbackReason? reason)
    {
        reason = null;
        FletFunction function = _module.Functions[lambda];
        if (!_functions.TryGetValue(lambda, out TypedFunction? typed) || functionName(lambda) is not { } target)
        {
            reason = new FletCFallbackReason("FLETC1511", $"Function value '{function.Name}' was not emitted.");
            return false;
        }

        StringBuilder call = new();
        call.Append(target).Append('(');
        for (int capture = 0; capture < function.Captures.Count; capture++)
            call.Append("closure->captures[").Append(capture).Append("], ");

        StringBuilder body = new();
        body.Append("static FrogletValue ").Append(InvokeName(lambda))
            .AppendLine("(FrogletClosure *closure, const FrogletValue *arguments, FrogletStatus *status) {");
        body.AppendLine("    (void)closure;");
        body.AppendLine("    (void)arguments;");
        for (int parameter = 0; parameter < typed.ParameterTypes.Length; parameter++)
        {
            FletParameterInfo info = function.Parameters[parameter];
            string? contract = info.RuntimeTypeName ?? info.TypeName;
            string argument = $"arguments[{parameter}]";
            if (info.IsReference)
            {
                reason = new FletCFallbackReason("FLETC1511",
                    $"Function value '{function.Name}' takes a ref parameter, which no unknown call can pass.");
                return false;
            }
            // A Result or an enum the function takes by value (a continuation's Result<T, Error>): its unbox
            // tests the enum, the variant and each payload's contract, as the contract check would, and fails
            // the call the same way.
            if (CValueModel.TryGetCType(_module, typed.ParameterTypes[parameter]) is { } sumParameter &&
                CValueModel.IsSumCType(sumParameter))
            {
                body.Append("    ").Append(sumParameter).Append(" p").Append(parameter).Append(" = ")
                    .Append(sumParameter).Append("_unbox(").Append(argument).AppendLine(", status);");
                body.AppendLine("    if (status->code != NULL)");
                body.AppendLine("        return froglet_null();");
                call.Append('p').Append(parameter).Append(", ");
                continue;
            }
            if (contract is not null)
            {
                if (checks.TryRegister(contract) is not { } table)
                {
                    reason = FletCFallbackReason.UnsupportedType(contract, $"a parameter of the function value '{function.Name}'");
                    return false;
                }
                body.Append("    if (!").Append(AcceptsExpression(contract, table, argument)).AppendLine(") {");
                body.Append("        froglet_fail(status, FROGLET_FIELD_CONTRACT, \"Parameter '")
                    .Append(info.Name).Append("' expects '").Append(contract.Replace("\"", "\\\"", StringComparison.Ordinal))
                    .AppendLine("'.\");");
                body.AppendLine("        return froglet_null();");
                body.AppendLine("    }");
            }

            // A record of scalars crosses into the function by value: its value struct, read out of the cell the
            // contract check above has just accepted. (A comparator over List<Point> is called this way by
            // froglet_list_sort; until then a function value taking such a record had no unknown call to compile.)
            int byValueRecord = CValueModel.TryGetByValueRecord(_module, typed.ParameterTypes[parameter]);
            if (byValueRecord >= 0 && contract is not null)
            {
                string cell = $"(({CValueModel.RecordCellName(byValueRecord)} *)froglet_as_record({argument}))";
                IEnumerable<string> members = Enumerable.Range(0, _module.Records[byValueRecord].Fields.Count)
                    .Select(field => $".{CValueModel.RecordFieldName(field)} = {cell}->{CValueModel.RecordFieldName(field)}");
                call.Append('(').Append(CValueModel.RecordValueName(byValueRecord)).Append("){ ")
                    .Append(string.Join(", ", members)).Append(" }, ");
                continue;
            }

            // A struct passed by value: unbox from the boxed struct object cell that the contract check accepted.
            if (IsBoxedValue(_module, typed.ParameterTypes[parameter].DynamicTypeName) &&
                TryResolveClass(_module, typed.ParameterTypes[parameter].DynamicTypeName) is { IsStruct: true } structParam)
            {
                UseBoxedStruct(structParam.Id);
                string valueName = StructValueName(structParam.Id);
                body.Append("    ").Append(valueName).Append(" p").Append(parameter).Append(" = ")
                    .Append(valueName).Append("_unbox(").Append(argument).AppendLine(", status);");
                body.AppendLine("    if (status->code != NULL)");
                body.AppendLine("        return froglet_null();");
                call.Append('p').Append(parameter).Append(", ");
                continue;
            }

            string? cType = CValueModel.TryGetCType(_module, typed.ParameterTypes[parameter]);
            // An Error crosses as its value: the boxed Error, or the error-class instance, read back.
            if (cType == CValueModel.ErrorCType)
            {
                body.Append("    ").Append(cType).Append(" p").Append(parameter).Append(" = froglet_error_unbox(")
                    .Append(argument).AppendLine(", status);");
                body.AppendLine("    if (status->code != NULL)");
                body.AppendLine("        return froglet_null();");
                call.Append('p').Append(parameter).Append(", ");
                continue;
            }
            string read = cType switch
            {
                "FrogletValue" => argument,
                "int64_t" => $"froglet_as_i64({argument})",
                "double" => $"froglet_to_f64({argument})",
                "bool" => $"froglet_as_bool({argument})",
                _ => string.Empty
            };
            if (read.Length == 0 || (cType is "int64_t" or "bool" && contract is null))
            {
                reason = FletCFallbackReason.UnsupportedType(typed.ParameterTypes[parameter].DisplayName,
                    $"a parameter of the function value '{function.Name}'");
                return false;
            }
            call.Append(read).Append(", ");
        }
        call.Append("status)");

        string? returnCType = typed.ReturnType.IsVoid ? "void" : CValueModel.TryGetCType(_module, typed.ReturnType);
        string box = returnCType switch
        {
            "void" => string.Empty,
            "FrogletValue" => "result",
            "int64_t" => "froglet_from_i64(result)",
            "double" => "froglet_from_f64(result)",
            "bool" => "froglet_from_bool(result)",
            _ => "?"
        };
        if (box == "?" && CValueModel.IsSumCType(returnCType))
            box = $"{returnCType}_box(result, status)";
        if (box == "?" && returnCType == CValueModel.ErrorCType)
            box = "froglet_error_box(result, status)";
        if (box == "?" && IsBoxedValue(_module, typed.ReturnType.DynamicTypeName) &&
            TryResolveClass(_module, typed.ReturnType.DynamicTypeName) is { IsStruct: true } structReturn)
        {
            UseBoxedStruct(structReturn.Id);
            box = $"{StructValueName(structReturn.Id)}_box(result, status)";
        }
        // A record of scalars comes back by value: a new cell holding its fields, as the virtual machine's record.
        int returnRecord = CValueModel.TryGetByValueRecord(_module, typed.ReturnType);
        if (returnRecord >= 0)
        {
            string cellType = CValueModel.RecordCellName(returnRecord);
            body.Append("    ").Append(CValueModel.RecordValueName(returnRecord)).Append(" result = ").Append(call).AppendLine(";");
            body.AppendLine("    if (status->code != NULL)");
            body.AppendLine("        return froglet_null();");
            body.Append("    FrogletValue boxed = froglet_record_new_bare(&")
                .Append(CValueModel.RecordDefinitionName(returnRecord)).AppendLine(", status);");
            body.AppendLine("    if (status->code != NULL)");
            body.AppendLine("        return froglet_null();");
            for (int field = 0; field < _module.Records[returnRecord].Fields.Count; field++)
                body.Append("    ((").Append(cellType).Append(" *)froglet_as_record(boxed))->")
                    .Append(CValueModel.RecordFieldName(field)).Append(" = result.")
                    .Append(CValueModel.RecordFieldName(field)).AppendLine(";");
            body.AppendLine("    return boxed;");
            body.AppendLine("}");
            builder.Append(body);
            goto afterInvoke;
        }
        if (box == "?" || returnRecord >= 0)
        {
            reason = FletCFallbackReason.UnsupportedType(typed.ReturnType.DisplayName,
                $"the result of the function value '{function.Name}'");
            return false;
        }
        if (returnCType == "void")
        {
            body.Append("    ").Append(call).AppendLine(";");
            body.AppendLine("    return froglet_null();");
        }
        else
        {
            body.Append("    ").Append(returnCType).Append(" result = ").Append(call).AppendLine(";");
            body.Append("    return ").Append(box).AppendLine(";");
        }
        body.AppendLine("}");
        builder.Append(body);

        afterInvoke:
        // The typed entry, where the function's own signature has one: the body with its cells.
        string typedEntry = "NULL";
        if (TryGetTypedSignature(_module, SignatureText(function)) is { } signature &&
            signature.Parameters.Length == typed.ParameterTypes.Length &&
            Enumerable.Range(0, signature.Parameters.Length).All(index =>
                CValueModel.TryGetCType(_module, typed.ParameterTypes[index]) == signature.Parameters[index]) &&
            CValueModel.TryGetCType(_module, typed.ReturnType) == signature.Result)
        {
            builder.Append("static ").Append(signature.Result).Append(' ').Append(TypedEntryName(lambda))
                .Append("(FrogletClosure *closure, ");
            for (int parameter = 0; parameter < signature.Parameters.Length; parameter++)
                builder.Append(signature.Parameters[parameter]).Append(" a").Append(parameter).Append(", ");
            builder.AppendLine("FrogletStatus *status) {");
            builder.AppendLine("    (void)closure;");
            builder.Append("    return ").Append(target).Append('(');
            for (int capture = 0; capture < function.Captures.Count; capture++)
                builder.Append("closure->captures[").Append(capture).Append("], ");
            for (int parameter = 0; parameter < signature.Parameters.Length; parameter++)
                builder.Append('a').Append(parameter).Append(", ");
            builder.AppendLine("status);");
            builder.AppendLine("}");
            typedEntry = $"(FrogletMethod){TypedEntryName(lambda)}";
        }

        builder.Append("static const FrogletFunctionDef ").Append(FunctionDefinitionName(lambda)).Append(" = { \"")
            .Append(function.Name.Replace("\"", "\\\"", StringComparison.Ordinal)).Append("\", ")
            .Append(Signature(SignatureText(function))).Append(", ").Append(function.ParameterCount).Append(", ")
            .Append(function.Captures.Count).Append(", ").Append(InvokeName(lambda)).Append(", ").Append(typedEntry)
            .AppendLine(" };");
        return true;
    }

    /// <summary>
    /// A contract check as a C expression of its own, where its answer is a kind test and a pointer compare:
    /// froglet_check_accepts switches over every shape and clang does not inline it, so a check made on a frame
    /// closure or object it could otherwise prove was paid as a call. The same answers as the table, from the
    /// same resolved contract; anything else stays the table's.
    /// </summary>
    internal string AcceptsExpression(string contract, string table, string value)
    {
        if (FletTypeFacts.IsFunctionType(contract))
        {
            return $"({value}.kind == FROGLET_FUNCTION && " +
                $"froglet_as_closure({value})->definition->signature == {Signature(contract)})";
        }
        if (TryResolveClass(_module, contract) is { } definition)
        {
            string orNull = contract.EndsWith('?') ? $"{value}.kind == FROGLET_NULL || " : string.Empty;
            IReadOnlyList<FletClass> members = ConcreteClassesOf(definition);
            if (members.Count == 0)
                return $"({orNull}false)";
            if (members.Count == 1)
            {
                if (members[0].IsStruct)
                    UseBoxedStruct(members[0].Id);
                else
                    UseClass(members[0].Id);
                return $"({orNull}froglet_is_object_of({value}, &{ClassDefinitionName(members[0].Id)}))";
            }
            return $"({orNull}froglet_is_instance({value}, &{UseClassSet(definition)}))";
        }

        FletRuntimeTypeCheck resolved = _module.GetRuntimeTypeCheck(contract);
        string nullable = resolved.Nullable ? $"{value}.kind == FROGLET_NULL || " : string.Empty;
        string? kind = resolved.Shape switch
        {
            FletRuntimeTypeCheck.Kind.ExactKind => resolved.ValueKind switch
            {
                FletValueKind.Bool => "FROGLET_BOOL",
                FletValueKind.Integer => "FROGLET_INTEGER",
                FletValueKind.Float => "FROGLET_FLOAT",
                _ => null
            },
            FletRuntimeTypeCheck.Kind.Numeric when resolved.Numeric is { BitWidth: 64 } numeric =>
                numeric.IsInteger ? "FROGLET_INTEGER" : "FROGLET_FLOAT",
            _ => null
        };
        if (kind is not null)
            return $"({nullable}{value}.kind == {kind})";
        if (resolved.Shape == FletRuntimeTypeCheck.Kind.Number)
            return $"({nullable}{value}.kind == FROGLET_INTEGER || {value}.kind == FROGLET_FLOAT)";
        return $"froglet_check_accepts(&{table}, {value})";
    }

    internal static string Literal(long value) => value == long.MinValue
        ? "INT64_MIN"
        : value.ToString(CultureInfo.InvariantCulture) + "LL";
}
