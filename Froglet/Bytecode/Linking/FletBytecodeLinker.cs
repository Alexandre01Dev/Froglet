using Froglet.Bytecode.Serialization;
using Froglet.Runtime;

namespace Froglet.Bytecode.Linking;

/// <summary>
/// Links a precompiled package's bytecode into a program compiled against the package's headers
/// (FROGLET_SPEC.md §15.5.4). The program keeps its tables and comes first; the package's tables follow. The package's
/// module initializer runs first, then the program's. Every reference of the program to a header function, class,
/// enum, record or static field goes to the package's own; the header's copies stay in the tables under a
/// <c>$linked:</c> name and nothing reaches them, and the program's initializer instructions that came from the
/// headers (their static field initializers) become jumps to the next instruction, since the package's run instead.
/// </summary>
internal sealed class FletBytecodeLinker
{
    internal const string LinkedPrefix = "$linked:";

    private readonly BytecodeModule _program;
    private readonly BytecodeModule _package;
    private readonly FletPackageExports _exports;
    private readonly IReadOnlyDictionary<int, string> _headerSources;
    private readonly List<string> _errors = [];

    // The program's references to the headers, by program index, to the package's index in the package's own tables.
    private readonly Dictionary<int, int> _headerFunctions = [];
    private readonly Dictionary<int, int> _headerClasses = [];
    private readonly Dictionary<int, int> _headerEnums = [];
    private readonly Dictionary<int, int> _headerRecords = [];
    private readonly Dictionary<int, int> _headerGlobals = [];
    private readonly Dictionary<string, string> _recordKeys = new(StringComparer.Ordinal);

    private int _packageInitializerLength;
    private int _programInitializerEnd;

    private FletBytecodeLinker(
        BytecodeModule program,
        BytecodeModule package,
        FletPackageExports exports,
        IReadOnlyDictionary<int, string> headerSources)
    {
        _program = program;
        _package = package;
        _exports = exports;
        _headerSources = headerSources;
    }

    /// <param name="program">The program, compiled against the package's headers.</param>
    /// <param name="package">The package's bytecode, read with the program's host.</param>
    /// <param name="exports">The package's exports, read from the same file.</param>
    /// <param name="headerSources">The program's sources that are the package's headers, by index, with their module.</param>
    /// <param name="errors">Why the two do not fit, when they do not; then the result is null.</param>
    public static BytecodeModule? Link(
        BytecodeModule program,
        BytecodeModule package,
        FletPackageExports exports,
        IReadOnlyDictionary<int, string> headerSources,
        out IReadOnlyList<string> errors)
    {
        FletBytecodeLinker linker = new(program, package, exports, headerSources);
        BytecodeModule? linked = linker.Run();
        errors = linker._errors;
        return linker._errors.Count == 0 ? linked : null;
    }

    private BytecodeModule? Run()
    {
        if (_package.Externs.Count > 0 || _package.EventHandlers.Count > 0)
            _errors.Add($"the bytecode of package '{_exports.Package}' has extern functions or event handlers, which a precompiled package may not have.");
        if (FirstEntryPoint(_package) is not { } packageEnd || _package.Instructions[packageEnd - 1].OpCode != OpCode.Halt)
        {
            _errors.Add($"the bytecode of package '{_exports.Package}' has no module initializer ending in Halt.");
            return null;
        }
        _packageInitializerLength = packageEnd - 1;
        _programInitializerEnd = FirstEntryPoint(_program) ?? _program.Instructions.Count;

        MatchFunctions();
        MatchTypes();
        MatchStaticFields();
        if (_errors.Count > 0)
            return null;
        return Build();
    }

    private static int? FirstEntryPoint(BytecodeModule module)
    {
        int first = module.Instructions.Count;
        foreach (FletFunction function in module.Functions)
            first = Math.Min(first, function.EntryPoint);
        return first == 0 ? null : first;
    }

    private bool IsHeaderInstruction(int index) =>
        _headerSources.ContainsKey(_program.Instructions[index].SourceIndex);

    private void MatchFunctions()
    {
        Dictionary<(string Module, string Name), int> exported = [];
        HashSet<(string, string)> ambiguous = [];
        foreach (FletPackageExport export in _exports.Functions)
        {
            if (!exported.TryAdd((export.Module, export.Name), export.FunctionId))
                ambiguous.Add((export.Module, export.Name));
        }
        for (int id = 0; id < _program.Functions.Count; id++)
        {
            FletFunction function = _program.Functions[id];
            if (function.EntryPoint >= _program.Instructions.Count ||
                !_headerSources.TryGetValue(_program.Instructions[function.EntryPoint].SourceIndex, out string? module))
                continue;
            if (ambiguous.Contains((module, function.Name)))
                _errors.Add($"'{function.Name}' of module '{module}' is ambiguous in the bytecode of package '{_exports.Package}'.");
            else if (exported.TryGetValue((module, function.Name), out int packageId))
                _headerFunctions[id] = packageId;
            else
                _errors.Add($"the bytecode of package '{_exports.Package}' has no '{function.Name}' in module '{module}': its headers and its bytecode do not come from the same build.");
        }
    }

    private void MatchTypes()
    {
        // The types both sides share: the package's public ones, and the compiler's own (Result), which every
        // module has.
        HashSet<string> exportedTypes = new(_exports.Types, StringComparer.Ordinal) { FletTypeFacts.Result };
        Dictionary<string, int> packageClasses = Index(_package.Classes.Select(definition => definition.Name));
        for (int id = 0; id < _program.Classes.Count; id++)
            Match(_program.Classes[id].Name, id, packageClasses, _headerClasses, exportedTypes, "class");

        Dictionary<string, int> packageEnums = Index(_package.Enums.Select(definition => definition.Name));
        for (int id = 0; id < _program.Enums.Count; id++)
            Match(_program.Enums[id].Name, id, packageEnums, _headerEnums, exportedTypes, "enum");

        Dictionary<string, int> packageRecords = Index(_package.Records.Select(definition => definition.Name));
        for (int id = 0; id < _program.Records.Count; id++)
        {
            if (Match(_program.Records[id].Name, id, packageRecords, _headerRecords, exportedTypes, "record"))
                _recordKeys[_program.Records[id].RuntimeTypeKey] = PackageRecordKey(_headerRecords[id]);
        }
        for (int id = 0; id < _package.Records.Count; id++)
            _recordKeys[_package.Records[id].RuntimeTypeKey] = PackageRecordKey(id);
    }

    private bool Match(
        string name,
        int programId,
        Dictionary<string, int> package,
        Dictionary<int, int> header,
        HashSet<string> exportedTypes,
        string what)
    {
        if (!package.TryGetValue(name, out int packageId))
        {
            if (exportedTypes.Contains(name))
                _errors.Add($"the bytecode of package '{_exports.Package}' has no {what} '{name}': its headers and its bytecode do not come from the same build.");
            return false;
        }
        if (!exportedTypes.Contains(name))
        {
            _errors.Add($"the {what} '{name}' of the program has the name of a type of package '{_exports.Package}'; rename one of them (FLET1310).");
            return false;
        }
        header[programId] = packageId;
        return true;
    }

    private static Dictionary<string, int> Index(IEnumerable<string> names)
    {
        Dictionary<string, int> index = new(StringComparer.Ordinal);
        int id = 0;
        foreach (string name in names)
            index.TryAdd(name, id++);
        return index;
    }

    private void MatchStaticFields()
    {
        Dictionary<string, int> packageGlobals = Index(_package.GlobalNames);
        foreach ((int programClass, int packageClass) in _headerClasses)
        {
            foreach (FletStaticField field in _program.Classes[programClass].StaticFields)
            {
                if (packageGlobals.TryGetValue(_program.GlobalNames[field.GlobalSlot], out int slot))
                    _headerGlobals[field.GlobalSlot] = slot;
                else
                    _errors.Add($"the bytecode of package '{_exports.Package}' has no static field '{_program.GlobalNames[field.GlobalSlot]}'.");
            }
            _ = packageClass;
        }
    }

    private string PackageRecordKey(int packageRecord) =>
        FletRecordDefinition.CreateRuntimeTypeKey(_program.Sources.Count + PackageSourceOf(packageRecord), packageRecord);

    private int PackageSourceOf(int packageRecord)
    {
        // The key's own source index, so that two records of the package stay two keys.
        string key = _package.Records[packageRecord].RuntimeTypeKey;
        string[] parts = key.TrimStart('\u001F').Split(':');
        return parts.Length == 3 && int.TryParse(parts[1], out int source) ? source : 0;
    }

    // ---- The linked module ----

    private int ConstantOffset => _program.Constants.Count;
    private int GlobalOffset => _program.GlobalNames.Count;
    private int FunctionOffset => _program.Functions.Count;
    private int ClassOffset => _program.Classes.Count;
    private int EnumOffset => _program.Enums.Count;
    private int RecordOffset => _program.Records.Count;
    private int SourceOffset => _program.Sources.Count;

    private int ProgramInstruction(int index) => _packageInitializerLength + index;

    private int PackageInstruction(int index) =>
        index <= _packageInitializerLength
            ? index // The package's Halt goes to the program's first instruction, which follows its initializer.
            : _packageInitializerLength + _program.Instructions.Count + (index - _packageInitializerLength - 1);

    private int ProgramFunction(int id) =>
        _headerFunctions.TryGetValue(id, out int package) ? FunctionOffset + package : id;

    private int ProgramClass(int id) =>
        _headerClasses.TryGetValue(id, out int package) ? ClassOffset + package : id;

    private int ProgramEnum(int id) =>
        _headerEnums.TryGetValue(id, out int package) ? EnumOffset + package : id;

    private int ProgramRecord(int id) =>
        _headerRecords.TryGetValue(id, out int package) ? RecordOffset + package : id;

    private int ProgramGlobal(int slot) =>
        _headerGlobals.TryGetValue(slot, out int package) ? GlobalOffset + package : slot;

    private BytecodeModule Build()
    {
        List<Instruction> instructions = new(_package.Instructions.Count - 1 + _program.Instructions.Count);
        for (int index = 0; index < _packageInitializerLength; index++)
            instructions.Add(Package(_package.Instructions[index]));
        for (int index = 0; index < _program.Instructions.Count; index++)
        {
            Instruction instruction = _program.Instructions[index];
            // The headers' static initializers: the package's own initializer has run them.
            instructions.Add(index < _programInitializerEnd && IsHeaderInstruction(index)
                ? new Instruction(OpCode.Jump, ProgramInstruction(index) + 1, 0, instruction.Span, instruction.SourceIndex)
                : Program(instruction));
        }
        for (int index = _packageInitializerLength + 1; index < _package.Instructions.Count; index++)
            instructions.Add(Package(_package.Instructions[index]));

        FletValue[] constants = [.. _program.Constants.Select(Constant), .. _package.Constants.Select(Constant)];
        string[] globalNames =
        [
            .. _program.GlobalNames.Select((name, slot) => _headerGlobals.ContainsKey(slot) ? LinkedPrefix + name : name),
            .. _package.GlobalNames
        ];
        FletFunction[] functions =
        [
            .. _program.Functions.Select(function => Function(function, ProgramInstruction, ProgramGlobal)),
            .. _package.Functions.Select(function => Function(function, PackageInstruction, slot => GlobalOffset + slot))
        ];
        FletClass[] classes =
        [
            .. _program.Classes.Select((definition, id) => _headerClasses.ContainsKey(id)
                ? Retired(definition)
                : Class(definition, ProgramClass, ProgramFunction, ProgramGlobal)),
            .. _package.Classes.Select(definition => Class(
                definition, id => ClassOffset + id, id => FunctionOffset + id, slot => GlobalOffset + slot))
        ];
        FletEnumDefinition[] enums =
        [
            .. _program.Enums.Select((definition, id) => _headerEnums.ContainsKey(id)
                ? definition with { Name = LinkedPrefix + definition.Name }
                : Enum(definition, definition.Id)),
            .. _package.Enums.Select(definition => Enum(definition, EnumOffset + definition.Id))
        ];
        FletRecordDefinition[] records =
        [
            .. _program.Records.Select((definition, id) => _headerRecords.ContainsKey(id)
                ? definition with { Name = LinkedPrefix + definition.Name, RuntimeTypeKey = $"\u001Frecord:linked:{id}" }
                : Record(definition, definition.Id, definition.RuntimeTypeKey)),
            .. _package.Records.Select(definition => Record(
                definition, RecordOffset + definition.Id, _recordKeys[definition.RuntimeTypeKey]))
        ];
        FletEventHandler[] events =
        [
            .. _program.EventHandlers.Select(handler => handler with { FunctionId = ProgramFunction(handler.FunctionId) })
        ];
        FletExportedGlobal[] exported =
        [
            .. _program.ExportedGlobals.Select(global => global with { TypeName = TypeName(global.TypeName) })
        ];

        return new BytecodeModule(
            [.. _program.Sources, .. _package.Sources],
            constants,
            [.. instructions],
            globalNames,
            exported,
            functions,
            classes,
            enums,
            records,
            events,
            [.. _program.Externs],
            DebugInfo(instructions.Count, functions.Length, globalNames.Length))
        {
            NewtypeErasures = _program.NewtypeErasures
        };
    }

    private Instruction Program(Instruction instruction) => Remap(
        instruction,
        ProgramInstruction,
        constant => constant,
        ProgramGlobal,
        ProgramFunction,
        ProgramClass,
        ProgramEnum,
        ProgramRecord,
        source => source);

    private Instruction Package(Instruction instruction) => Remap(
        instruction,
        PackageInstruction,
        constant => ConstantOffset + constant,
        slot => GlobalOffset + slot,
        id => FunctionOffset + id,
        id => ClassOffset + id,
        id => EnumOffset + id,
        id => RecordOffset + id,
        source => SourceOffset + source);

    private static Instruction Remap(
        Instruction instruction,
        Func<int, int> target,
        Func<int, int> constant,
        Func<int, int> global,
        Func<int, int> function,
        Func<int, int> @class,
        Func<int, int> @enum,
        Func<int, int> record,
        Func<int, int> source)
    {
        int operand = instruction.Operand;
        int operand2 = instruction.Operand2;
        switch (instruction.OpCode)
        {
            case OpCode.LoadConstant:
            case OpCode.CreateNativePropertyReference:
            case OpCode.GetNativeProperty:
            case OpCode.CheckType:
            case OpCode.TypeIs:
            case OpCode.CastType:
            case OpCode.CallObjectMethod:
            case OpCode.CallNativeMethod:
                operand = constant(operand);
                break;
            case OpCode.LoadGlobal:
            case OpCode.StoreGlobal:
            case OpCode.CreateGlobalReference:
            case OpCode.FreshGlobalCell:
                operand = global(operand);
                break;
            case OpCode.CreateObjectFieldReference:
            case OpCode.GetObjectField:
            case OpCode.SetObjectField:
            case OpCode.InitializeObjectField:
                operand2 = @class(operand2);
                break;
            case OpCode.CreateObject:
                operand = @class(operand);
                break;
            case OpCode.EnterTry:
                operand = target(operand);
                operand2 = constant(operand2);
                break;
            case OpCode.Jump:
            case OpCode.JumpIfFalse:
                operand = target(operand);
                break;
            case OpCode.CallFlet:
            case OpCode.MakeClosure:
                operand = function(operand);
                break;
            case OpCode.MakeEnum:
            case OpCode.IsEnumVariant:
                operand = @enum(operand);
                break;
            case OpCode.MakeRecord:
            case OpCode.CopyRecord:
                operand = record(operand);
                break;
            case OpCode.GetRecordField:
            case OpCode.UpdateRecordField:
                operand2 = record(operand2);
                break;
        }
        return instruction with { Operand = operand, Operand2 = operand2, SourceIndex = source(instruction.SourceIndex) };
    }

    private FletValue Constant(FletValue value) =>
        value.Kind == FletValueKind.String && value.AsString() is var text && text.Contains('\u001F')
            ? FletValue.FromString(TypeName(text)!)
            : value;

    /// <summary>A type name with every record key of the two modules replaced by its key in the linked module.</summary>
    private string? TypeName(string? name)
    {
        if (name is null || !name.Contains('\u001F') || _recordKeys.Count == 0)
            return name;
        foreach ((string from, string to) in _recordKeys)
        {
            if (from.Length > 0 && from != to)
                name = name.Replace(from + FletRecordDefinition.RuntimeTypeDisplaySeparator, to + FletRecordDefinition.RuntimeTypeDisplaySeparator, StringComparison.Ordinal);
        }
        return _recordKeys.TryGetValue(name, out string? whole) ? whole : name;
    }

    private IReadOnlyList<string> TypeNames(IReadOnlyList<string> names) => [.. names.Select(name => TypeName(name)!)];

    private IReadOnlyList<string>? OptionalTypeNames(IReadOnlyList<string>? names) =>
        names is null ? null : TypeNames(names);

    private FletFunction Function(FletFunction function, Func<int, int> instruction, Func<int, int> global) =>
        function with
        {
            EntryPoint = instruction(function.EntryPoint),
            Parameters = [.. function.Parameters.Select(Parameter)],
            ReturnTypeName = TypeName(function.ReturnTypeName),
            RuntimeReturnTypeName = TypeName(function.RuntimeReturnTypeName),
            Captures = [.. function.Captures.Select(capture => capture.Source == FletCaptureSource.Global
                ? capture with { Slot = global(capture.Slot) }
                : capture)],
            CellTypeNames = function.CellTypeNames?.ToDictionary(pair => pair.Key, pair => TypeName(pair.Value)!),
            CaptureTypeNames = function.CaptureTypeNames?.Select(TypeName).ToArray(),
            LocalTypeNames = function.LocalTypeNames?.ToDictionary(pair => pair.Key, pair => TypeName(pair.Value)!)
        };

    private FletParameterInfo Parameter(FletParameterInfo parameter) =>
        parameter with { TypeName = TypeName(parameter.TypeName), RuntimeTypeName = TypeName(parameter.RuntimeTypeName) };

    private FletClass Class(FletClass definition, Func<int, int> @class, Func<int, int> function, Func<int, int> global) =>
        definition with
        {
            Id = @class(definition.Id),
            BaseClassId = definition.BaseClassId is { } baseId ? @class(baseId) : null,
            InterfaceNames = TypeNames(definition.InterfaceNames),
            CompatibleClassIds = [.. definition.CompatibleClassIds.Select(@class)],
            AssignableTypeNames = TypeNames(definition.AssignableTypeNames),
            Fields = [.. definition.Fields.Select(field => field with
            {
                TypeName = TypeName(field.TypeName),
                RuntimeTypeName = TypeName(field.RuntimeTypeName)
            })],
            StaticFields = [.. definition.StaticFields.Select(field => field with
            {
                GlobalSlot = global(field.GlobalSlot),
                TypeName = TypeName(field.TypeName),
                RuntimeTypeName = TypeName(field.RuntimeTypeName)
            })],
            Constructor = Constructor(definition.Constructor, function),
            Constructors = [.. definition.Constructors.Select(constructor => Constructor(constructor, function)!)],
            Methods = [.. definition.Methods.Select(method => Method(method, function))],
            StaticMethods = [.. definition.StaticMethods.Select(method => Method(method, function))]
        };

    private static FletClass Retired(FletClass definition) =>
        definition with { Name = LinkedPrefix + definition.Name, IsExported = false };

    private FletConstructor? Constructor(FletConstructor? constructor, Func<int, int> function) =>
        constructor is null
            ? null
            : constructor with
            {
                FunctionId = function(constructor.FunctionId),
                Parameters = [.. constructor.Parameters.Select(Parameter)]
            };

    private FletMethod Method(FletMethod method, Func<int, int> function) =>
        method with
        {
            FunctionId = method.FunctionId < 0 ? method.FunctionId : function(method.FunctionId),
            ReturnTypeName = TypeName(method.ReturnTypeName),
            RuntimeReturnTypeName = TypeName(method.RuntimeReturnTypeName)
        };

    private FletEnumDefinition Enum(FletEnumDefinition definition, int id) =>
        definition with
        {
            Id = id,
            Variants = [.. definition.Variants.Select(variant => variant with
            {
                PayloadTypes = TypeNames(variant.PayloadTypes),
                RuntimePayloadTypes = OptionalTypeNames(variant.RuntimePayloadTypes)
            })]
        };

    private FletRecordDefinition Record(FletRecordDefinition definition, int id, string key) =>
        definition with
        {
            Id = id,
            RuntimeTypeKey = key,
            Fields = [.. definition.Fields.Select(field => field with
            {
                TypeName = TypeName(field.TypeName)!,
                RuntimeTypeName = TypeName(field.RuntimeTypeName)
            })]
        };

    private FletDebugInfo DebugInfo(int instructionCount, int functionCount, int globalCount)
    {
        FletDebugInfo program = _program.DebugInfo;
        FletSequencePoint[] sequencePoints =
        [
            .. program.SequencePoints.Select(point => point with { Instruction = ProgramInstruction(point.Instruction) })
        ];
        FletValuePoint[] valuePoints =
        [
            .. program.ValuePoints.Select(point => point with
            {
                Instruction = ProgramInstruction(point.Instruction),
                ResultInstruction = point.ResultInstruction < 0 ? point.ResultInstruction : ProgramInstruction(point.ResultInstruction)
            })
        ];
        IReadOnlyList<FletLocalVariableInfo>[] functionLocals = new IReadOnlyList<FletLocalVariableInfo>[functionCount];
        IReadOnlyList<string?>[] upvalueNames = new IReadOnlyList<string?>[functionCount];
        for (int id = 0; id < functionCount; id++)
        {
            functionLocals[id] = id < _program.Functions.Count ? Locals(program.GetLocals(id)) : [];
            upvalueNames[id] = id < _program.Functions.Count ? program.GetUpvalueNames(id) : [];
        }
        string?[] globalTypes = new string?[globalCount];
        int[] declarations = new int[globalCount];
        for (int slot = 0; slot < globalCount; slot++)
        {
            bool own = slot < _program.GlobalNames.Count;
            globalTypes[slot] = own ? TypeName(program.GetGlobalTypeName(slot)) : null;
            declarations[slot] = own ? ProgramInstruction(program.GetGlobalDeclarationInstruction(slot)) : 0;
        }
        return new FletDebugInfo(
            sequencePoints,
            Locals(program.GetLocals(FletDebugInfo.ModuleInitializer)),
            functionLocals,
            upvalueNames,
            instructionCount,
            globalTypes,
            declarations,
            valuePoints);
    }

    private IReadOnlyList<FletLocalVariableInfo> Locals(IReadOnlyList<FletLocalVariableInfo> locals) =>
    [
        .. locals.Select(local => local with
        {
            TypeName = TypeName(local.TypeName),
            StartInstruction = ProgramInstruction(local.StartInstruction),
            EndInstruction = ProgramInstruction(local.EndInstruction)
        })
    ];
}
