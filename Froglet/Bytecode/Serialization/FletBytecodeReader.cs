using System.Buffers.Binary;
using System.Text;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Bytecode.Serialization;

/// <summary>
/// Reads the layout <see cref="FletBytecodeWriter"/> writes. Every count is checked against the bytes left before
/// anything is allocated, every index against the table it names, every tag against the file's tables, so a
/// hostile file costs at most its own size and ends in a <see cref="FletBytecodeFormatException"/>.
/// </summary>
internal sealed class FletBytecodeReader
{
    private const string Malformed = "FLET6001";

    private readonly byte[] _data;
    private readonly FletHost? _host;
    private string[] _strings = [];
    private SourceText[] _sources = [];
    private int[] _nativeIds = [];
    private bool _hasSourceText;

    public FletBytecodeReader(ReadOnlySpan<byte> bytes, FletHost? host)
    {
        _data = bytes.ToArray();
        _host = host;
    }

    public static IReadOnlyList<string> ReadImportsOnly(ReadOnlySpan<byte> bytes)
    {
        FletBytecodeReader reader = new(bytes, host: null);
        List<string> imports = [];
        reader.ReadSections(onNatives: source =>
        {
            int count = source.Count();
            for (int index = 0; index < count; index++)
            {
                imports.Add(reader.Str(source));
                source.Bool();
            }
        });
        return imports;
    }

    public static FletPackageExports? ReadPackageExportsOnly(ReadOnlySpan<byte> bytes)
    {
        FletBytecodeReader reader = new(bytes, host: null);
        int functionCount = 0;
        FletPackageExports? exports = null;
        reader.ReadSections(
            onFunctions: source =>
            {
                functionCount = source.Count();
                source.Skip(source.Remaining);
            },
            onPackage: source => exports = reader.ReadPackage(source, functionCount));
        return exports;
    }

    private FletPackageExports ReadPackage(ByteSource source, int functionCount)
    {
        long offset = source.Offset;
        int layout = source.Index();
        if (layout != FletPackageExports.Layout)
            throw new FletBytecodeFormatException(Malformed, $"package exports of layout {layout}; this Froglet reads layout {FletPackageExports.Layout}.", offset);
        string package = Str(source);
        int moduleCount = source.Count();
        string[] modules = new string[moduleCount];
        for (int index = 0; index < moduleCount; index++)
            modules[index] = Str(source);
        int count = source.Count();
        FletPackageExport[] functions = new FletPackageExport[count];
        for (int index = 0; index < count; index++)
        {
            string module = Str(source);
            string name = Str(source);
            long idOffset = source.Offset;
            int id = source.Index();
            if ((uint)id >= (uint)functionCount)
                throw new FletBytecodeFormatException(Malformed, $"the export '{name}' names function {id} of {functionCount}.", idOffset);
            functions[index] = new FletPackageExport(module, name, id);
        }
        int typeCount = source.Count();
        string[] types = new string[typeCount];
        for (int index = 0; index < typeCount; index++)
            types[index] = Str(source);
        return new FletPackageExports(package, modules, functions, types);
    }

    public BytecodeModule Read()
    {
        FletValue[] constants = [];
        Instruction[] instructions = [];
        string[] globalNames = [];
        FletExportedGlobal[] exported = [];
        FletFunction[] functions = [];
        FletClass[] classes = [];
        FletEnumDefinition[] enums = [];
        FletRecordDefinition[] records = [];
        FletEventHandler[] events = [];
        ByteSource? debug = null;

        ReadSections(
            onNatives: ReadNatives,
            onConstants: source => constants = ReadConstants(source),
            onCode: source => instructions = ReadCode(source),
            onGlobals: source => (globalNames, exported) = ReadGlobals(source),
            onFunctions: source => functions = ReadFunctions(source),
            onClasses: source => classes = ReadClasses(source),
            onEnums: source => enums = ReadEnums(source),
            onRecords: source => records = ReadRecords(source),
            onEvents: source => events = ReadEvents(source),
            onDebug: source => debug = source,
            onLocalTypes: source => ReadLocalTypes(source, functions));

        FletDebugInfo? debugInfo = debug is null ? null : ReadDebug(debug, instructions.Length, functions.Length, globalNames.Length);
        return new BytecodeModule(
            _sources, constants, instructions, globalNames, exported, functions, classes, enums, records, events,
            externs: null, debugInfo);
    }

    /// <summary>Walks the header and the sections in their fixed order, handing each known one to its reader.</summary>
    private void ReadSections(
        Action<ByteSource>? onNatives = null,
        Action<ByteSource>? onConstants = null,
        Action<ByteSource>? onCode = null,
        Action<ByteSource>? onGlobals = null,
        Action<ByteSource>? onFunctions = null,
        Action<ByteSource>? onClasses = null,
        Action<ByteSource>? onEnums = null,
        Action<ByteSource>? onRecords = null,
        Action<ByteSource>? onEvents = null,
        Action<ByteSource>? onDebug = null,
        Action<ByteSource>? onPackage = null,
        Action<ByteSource>? onLocalTypes = null)
    {
        ByteSource file = new(_data, 0, _data.Length);
        if (_data.Length < 12 || !_data.AsSpan(0, 4).SequenceEqual(FletBytecodeFile.Magic))
            throw new FletBytecodeFormatException(Malformed, "this is not a Froglet bytecode file (no 'FLBC' header).", 0);
        file.Skip(4);
        int major = file.UInt16();
        int minor = file.UInt16();
        if (major != FletBytecodeFile.FormatMajor)
        {
            throw new FletBytecodeFormatException(
                "FLET6002",
                $"the file is bytecode format {major}.{minor}; this Froglet reads format {FletBytecodeFile.FormatMajor}.x " +
                "only: build the mod again with this version of frog.",
                4);
        }
        uint flags = file.UInt32();
        if ((flags & ~(FletBytecodeFile.FlagHasDebugInfo | FletBytecodeFile.FlagHasSourceText)) != 0)
            throw new FletBytecodeFormatException(Malformed, $"unknown header flags 0x{flags:X}.", 8);
        _hasSourceText = (flags & FletBytecodeFile.FlagHasSourceText) != 0;
        bool hasDebug = (flags & FletBytecodeFile.FlagHasDebugInfo) != 0;

        byte[] required =
        [
            FletBytecodeFile.SectionStrings, FletBytecodeFile.SectionSources, FletBytecodeFile.SectionNatives,
            FletBytecodeFile.SectionConstants, FletBytecodeFile.SectionCode, FletBytecodeFile.SectionGlobals,
            FletBytecodeFile.SectionFunctions, FletBytecodeFile.SectionClasses, FletBytecodeFile.SectionEnums,
            FletBytecodeFile.SectionRecords, FletBytecodeFile.SectionEvents
        ];
        int next = 0;
        bool sawDebug = false;
        bool sawPackage = false;
        bool sawLocalTypes = false;
        while (!file.AtEnd)
        {
            long tagOffset = file.Offset;
            byte tag = file.Byte();
            int length = file.Count();
            ByteSource section = file.Slice(length);
            if (next < required.Length && tag == required[next])
            {
                next++;
                Action<ByteSource>? handler = tag switch
                {
                    FletBytecodeFile.SectionStrings => ReadStrings,
                    FletBytecodeFile.SectionSources => ReadSources,
                    FletBytecodeFile.SectionNatives => onNatives,
                    FletBytecodeFile.SectionConstants => onConstants,
                    FletBytecodeFile.SectionCode => onCode,
                    FletBytecodeFile.SectionGlobals => onGlobals,
                    FletBytecodeFile.SectionFunctions => onFunctions,
                    FletBytecodeFile.SectionClasses => onClasses,
                    FletBytecodeFile.SectionEnums => onEnums,
                    FletBytecodeFile.SectionRecords => onRecords,
                    FletBytecodeFile.SectionEvents => onEvents,
                    _ => null
                };
                if (handler is null)
                    continue;
                handler(section);
                section.ExpectEnd();
            }
            else if (tag == FletBytecodeFile.SectionDebug && next == required.Length && hasDebug && !sawDebug)
            {
                sawDebug = true;
                onDebug?.Invoke(section);
            }
            else if (tag == FletBytecodeFile.SectionPackage && next == required.Length && !sawPackage)
            {
                sawPackage = true;
                if (onPackage is not null)
                {
                    onPackage(section);
                    section.ExpectEnd();
                }
            }
            else if (tag == FletBytecodeFile.SectionLocalTypes && next == required.Length && !sawLocalTypes)
            {
                sawLocalTypes = true;
                if (onLocalTypes is not null)
                {
                    onLocalTypes(section);
                    section.ExpectEnd();
                }
            }
            else if ((tag & FletBytecodeFile.OptionalSectionBit) != 0 && tag != FletBytecodeFile.SectionDebug &&
                     tag != FletBytecodeFile.SectionPackage && tag != FletBytecodeFile.SectionLocalTypes &&
                     next == required.Length)
            {
                // An optional section of a later minor version: skipped.
            }
            else
            {
                string expected = next < required.Length ? $"section {required[next]}" : "the end of the file";
                throw new FletBytecodeFormatException(
                    Malformed, $"section {tag} where {expected} was expected.", tagOffset);
            }
        }
        if (next < required.Length)
            throw new FletBytecodeFormatException(Malformed, $"the file ends before section {required[next]}.", file.Offset);
        if (hasDebug && !sawDebug)
            throw new FletBytecodeFormatException(Malformed, "the header announces debug information the file lacks.", file.Offset);
    }

    private void ReadStrings(ByteSource source)
    {
        int count = source.Count();
        _strings = new string[count];
        for (int index = 0; index < count; index++)
            _strings[index] = source.Utf8();
    }

    private string Str(ByteSource source)
    {
        long offset = source.Offset;
        int id = source.Index();
        if ((uint)id >= (uint)_strings.Length)
            throw new FletBytecodeFormatException(Malformed, $"string {id} of {_strings.Length}.", offset);
        return _strings[id];
    }

    private string? OptStr(ByteSource source)
    {
        long offset = source.Offset;
        int id = source.Index();
        if (id == 0)
            return null;
        if ((uint)(id - 1) >= (uint)_strings.Length)
            throw new FletBytecodeFormatException(Malformed, $"string {id - 1} of {_strings.Length}.", offset);
        return _strings[id - 1];
    }

    private void ReadSources(ByteSource source)
    {
        int count = source.Count();
        if (count == 0)
            throw new FletBytecodeFormatException(Malformed, "a module has at least one source.", source.Offset);
        _sources = new SourceText[count];
        for (int index = 0; index < count; index++)
        {
            long offset = source.Offset;
            string path = Str(source);
            if (string.IsNullOrWhiteSpace(path))
                throw new FletBytecodeFormatException(Malformed, "a source without a path.", offset);
            string text = _hasSourceText ? source.Utf8() : string.Empty;
            _sources[index] = SourceText.From(text, path);
        }
    }

    private void ReadNatives(ByteSource source)
    {
        int count = source.Count();
        _nativeIds = new int[count];
        for (int index = 0; index < count; index++)
        {
            long offset = source.Offset;
            string name = Str(source);
            bool isGlobal = source.Bool();
            if (_host is null)
                continue;
            if (!_host.TryResolveFunction(name, out NativeFunctionDescriptor? function) || function is null ||
                !string.Equals(function.QualifiedName, name, StringComparison.Ordinal))
            {
                throw new FletBytecodeFormatException(
                    "FLET6003", $"the code calls '{name}', which this host does not provide.", offset);
            }
            if (function.IsGlobalValue != isGlobal)
            {
                throw new FletBytecodeFormatException(
                    "FLET6003",
                    $"the code reads '{name}' as a {(isGlobal ? "native global" : "function")}, and this host provides " +
                    $"a {(function.IsGlobalValue ? "native global" : "function")}.",
                    offset);
            }
            _nativeIds[index] = function.Id;
        }
    }

    private FletValue[] ReadConstants(ByteSource source)
    {
        int count = source.Count();
        FletValue[] constants = new FletValue[count];
        for (int index = 0; index < count; index++)
            constants[index] = Constant(source);
        return constants;
    }

    private FletValue Constant(ByteSource source)
    {
        long offset = source.Offset;
        byte tag = source.Byte();
        switch (tag)
        {
            case FletBytecodeFile.ConstantNull:
                return FletValue.Null;
            case FletBytecodeFile.ConstantFalse:
                return FletValue.False;
            case FletBytecodeFile.ConstantTrue:
                return FletValue.True;
            case FletBytecodeFile.ConstantInteger:
                return FletValue.FromInteger(source.Long());
            case FletBytecodeFile.ConstantFloat:
                return FletValue.FromFloat(source.Double());
            case FletBytecodeFile.ConstantString:
                return FletValue.FromString(Str(source));
            case FletBytecodeFile.ConstantLength:
            {
                double value = source.Double();
                LengthUnit unit = Tag(source, FletBytecodeFile.LengthUnitByTag, "length unit");
                if (!double.IsFinite(value))
                    throw new FletBytecodeFormatException(Malformed, "a Length constant that is not finite.", offset);
                return FletValue.FromLength(new Length(value, unit));
            }
            case FletBytecodeFile.ConstantLengthUnit:
                return FletValue.FromLengthUnit(Tag(source, FletBytecodeFile.LengthUnitByTag, "length unit"));
            default:
                throw new FletBytecodeFormatException(Malformed, $"unknown constant tag {tag}.", offset);
        }
    }

    private T Tag<T>(ByteSource source, T[] table, string what)
    {
        long offset = source.Offset;
        int tag = source.Index();
        if ((uint)tag >= (uint)table.Length)
            throw new FletBytecodeFormatException(Malformed, $"unknown {what} tag {tag}.", offset);
        return table[tag];
    }

    private int SourceIndex(ByteSource source)
    {
        long offset = source.Offset;
        int index = source.Index();
        if ((uint)index >= (uint)_sources.Length)
            throw new FletBytecodeFormatException(Malformed, $"source {index} of {_sources.Length}.", offset);
        return index;
    }

    private TextSpan Span(ByteSource source, int sourceIndex)
    {
        if (!_hasSourceText)
            return default;
        long offset = source.Offset;
        int start = source.Index();
        int length = source.Index();
        if ((long)start + length > _sources[sourceIndex].Length)
        {
            throw new FletBytecodeFormatException(
                Malformed, $"a span ({start}, {length}) past the end of source {sourceIndex}.", offset);
        }
        return new TextSpan(start, length);
    }

    private Instruction[] ReadCode(ByteSource source)
    {
        int count = source.Count();
        Instruction[] instructions = new Instruction[count];
        for (int index = 0; index < count; index++)
        {
            OpCode opCode = Tag(source, FletBytecodeFile.OpCodeByTag, "opcode");
            long operandOffset = source.Offset;
            int operand = source.Int();
            int operand2 = source.Int();
            int sourceIndex = SourceIndex(source);
            TextSpan span = Span(source, sourceIndex);
            if (opCode == OpCode.CallNative)
            {
                if ((uint)operand >= (uint)_nativeIds.Length)
                {
                    throw new FletBytecodeFormatException(
                        Malformed, $"native function {operand} of {_nativeIds.Length}.", operandOffset);
                }
                operand = _nativeIds[operand];
            }
            else if (opCode == OpCode.CreateCollection)
            {
                if ((uint)operand >= (uint)FletBytecodeFile.ValueKindByTag.Length)
                    throw new FletBytecodeFormatException(Malformed, $"unknown value kind tag {operand}.", operandOffset);
                operand = (int)FletBytecodeFile.ValueKindByTag[operand];
            }
            instructions[index] = new Instruction(opCode, operand, operand2, span, sourceIndex);
        }
        return instructions;
    }

    private (string[] Names, FletExportedGlobal[] Exported) ReadGlobals(ByteSource source)
    {
        int count = source.Count();
        string[] names = new string[count];
        for (int index = 0; index < count; index++)
            names[index] = Str(source);
        int exportedCount = source.Count();
        FletExportedGlobal[] exported = new FletExportedGlobal[exportedCount];
        for (int index = 0; index < exportedCount; index++)
            exported[index] = new FletExportedGlobal(Str(source), source.Index(), OptStr(source));
        return (names, exported);
    }

    private FletParameterInfo[] Parameters(ByteSource source)
    {
        int count = source.Count();
        FletParameterInfo[] parameters = new FletParameterInfo[count];
        for (int index = 0; index < count; index++)
        {
            string name = Str(source);
            string? type = OptStr(source);
            string? runtimeType = OptStr(source);
            bool isReference = source.Bool();
            parameters[index] = new FletParameterInfo(name, type, isReference) { RuntimeTypeName = runtimeType };
        }
        return parameters;
    }

    private FletFunction[] ReadFunctions(ByteSource source)
    {
        int count = source.Count();
        FletFunction[] functions = new FletFunction[count];
        for (int index = 0; index < count; index++)
        {
            string name = Str(source);
            int entry = source.Index();
            FletParameterInfo[] parameters = Parameters(source);
            int localCount = source.Index();
            string? returnType = OptStr(source);
            string? runtimeReturnType = OptStr(source);
            int[] capturedLocals = new int[source.Count()];
            for (int slot = 0; slot < capturedLocals.Length; slot++)
                capturedLocals[slot] = source.Index();
            FletCapture[] captures = new FletCapture[source.Count()];
            for (int capture = 0; capture < captures.Length; capture++)
                captures[capture] = new FletCapture(Tag(source, FletBytecodeFile.CaptureSourceByTag, "capture"), source.Index());

            Dictionary<int, string>? cellTypes = null;
            int cellCount = source.CountPlusOne();
            if (cellCount >= 0)
            {
                cellTypes = new Dictionary<int, string>(cellCount);
                for (int cell = 0; cell < cellCount; cell++)
                {
                    long offset = source.Offset;
                    int slot = source.Index();
                    if (!cellTypes.TryAdd(slot, Str(source)))
                        throw new FletBytecodeFormatException(Malformed, $"cell {slot} typed twice.", offset);
                }
            }
            string?[]? captureTypes = null;
            int captureTypeCount = source.CountPlusOne();
            if (captureTypeCount >= 0)
            {
                captureTypes = new string?[captureTypeCount];
                for (int capture = 0; capture < captureTypeCount; capture++)
                    captureTypes[capture] = OptStr(source);
            }

            functions[index] = new FletFunction(name, entry, parameters, localCount, returnType)
            {
                RuntimeReturnTypeName = runtimeReturnType,
                CapturedLocals = capturedLocals,
                Captures = captures,
                CellTypeNames = cellTypes,
                CaptureTypeNames = captureTypes
            };
        }
        return functions;
    }

    /// <summary>Gives each function the declared local types section 0x83 holds for it (FletFunction.LocalTypeNames).</summary>
    private void ReadLocalTypes(ByteSource source, FletFunction[] functions)
    {
        long offset = source.Offset;
        int layout = source.Index();
        if (layout != FletBytecodeFile.LocalTypesLayout)
            throw new FletBytecodeFormatException(Malformed, $"local types of layout {layout}; this Froglet reads layout {FletBytecodeFile.LocalTypesLayout}.", offset);
        offset = source.Offset;
        int count = source.Count();
        if (count != functions.Length)
            throw new FletBytecodeFormatException(Malformed, $"local types for {count} functions of {functions.Length}.", offset);
        for (int index = 0; index < count; index++)
        {
            int typed = source.CountPlusOne();
            if (typed < 0)
                continue;
            FletFunction function = functions[index];
            Dictionary<int, string> types = new(typed);
            int previous = -1;
            for (int local = 0; local < typed; local++)
            {
                offset = source.Offset;
                int slot = source.Index();
                if (slot <= previous || slot >= function.LocalCount)
                {
                    throw new FletBytecodeFormatException(
                        Malformed,
                        $"function {index} types local {slot} of {function.LocalCount} after local {previous}.",
                        offset);
                }
                previous = slot;
                types.Add(slot, Str(source));
            }
            functions[index] = function with { LocalTypeNames = types };
        }
    }

    private string[] Strings(ByteSource source)
    {
        string[] values = new string[source.Count()];
        for (int index = 0; index < values.Length; index++)
            values[index] = Str(source);
        return values;
    }

    private FletMethod Method(ByteSource source)
    {
        string name = Str(source);
        string sourceName = Str(source);
        int functionId = source.Int(); // -1 for an abstract method
        int parameterCount = source.Index();
        string? returnType = OptStr(source);
        string? runtimeReturnType = OptStr(source);
        bool isAbstract = source.Bool();
        return new FletMethod(name, functionId, parameterCount, returnType, isAbstract)
        {
            RuntimeReturnTypeName = runtimeReturnType,
            SourceName = sourceName
        };
    }

    private FletConstructor Constructor(ByteSource source)
    {
        int functionId = source.Index();
        FletParameterInfo[] parameters = Parameters(source);
        return new FletConstructor(functionId, parameters) { Name = OptStr(source) };
    }

    private static byte Flags(ByteSource source, int allowed)
    {
        long offset = source.Offset;
        byte flags = source.Byte();
        if ((flags & ~allowed) != 0)
            throw new FletBytecodeFormatException(Malformed, $"unknown flags 0x{flags:X2}.", offset);
        return flags;
    }

    private FletClass[] ReadClasses(ByteSource source)
    {
        int count = source.Count();
        FletClass[] classes = new FletClass[count];
        for (int index = 0; index < count; index++)
        {
            int id = source.Index();
            string name = Str(source);
            byte flags = Flags(source, 0b1111);
            int baseId = source.Index();
            string[] interfaces = Strings(source);
            int[] compatible = new int[source.Count()];
            for (int item = 0; item < compatible.Length; item++)
                compatible[item] = source.Index();
            string[] assignable = Strings(source);

            FletField[] fields = new FletField[source.Count()];
            for (int field = 0; field < fields.Length; field++)
            {
                string fieldName = Str(source);
                string? type = OptStr(source);
                string? runtimeType = OptStr(source);
                byte fieldFlags = Flags(source, 0b111);
                FletFieldDefaultKind defaultKind = Tag(source, FletBytecodeFile.FieldDefaultByTag, "field default");
                FletValue defaultValue = Constant(source);
                fields[field] = new FletField(
                    fieldName, type, (fieldFlags & 1) != 0, (fieldFlags & 2) != 0, (fieldFlags & 4) != 0, defaultValue,
                    defaultKind) { RuntimeTypeName = runtimeType };
            }
            FletStaticField[] staticFields = new FletStaticField[source.Count()];
            for (int field = 0; field < staticFields.Length; field++)
            {
                string fieldName = Str(source);
                string? type = OptStr(source);
                string? runtimeType = OptStr(source);
                byte fieldFlags = Flags(source, 0b111);
                int slot = source.Index();
                staticFields[field] = new FletStaticField(
                    fieldName, type, (fieldFlags & 1) != 0, (fieldFlags & 2) != 0, (fieldFlags & 4) != 0, slot)
                { RuntimeTypeName = runtimeType };
            }
            FletConstructor[] constructors = new FletConstructor[source.Count()];
            for (int constructor = 0; constructor < constructors.Length; constructor++)
                constructors[constructor] = Constructor(source);
            long unnamedOffset = source.Offset;
            FletConstructor? unnamed = source.Index() switch
            {
                0 => null,
                1 => IndexInto(source, constructors, unnamedOffset),
                2 => Constructor(source),
                var other => throw new FletBytecodeFormatException(
                    Malformed, $"unknown constructor form {other}.", unnamedOffset)
            };
            FletMethod[] methods = new FletMethod[source.Count()];
            for (int method = 0; method < methods.Length; method++)
                methods[method] = Method(source);
            FletMethod[] staticMethods = new FletMethod[source.Count()];
            for (int method = 0; method < staticMethods.Length; method++)
                staticMethods[method] = Method(source);

            classes[index] = new FletClass(
                id, name, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, baseId == 0 ? null : baseId - 1,
                interfaces, compatible, assignable, fields, staticFields, unnamed, methods, staticMethods,
                (flags & 8) != 0)
            {
                Constructors = constructors
            };
        }
        return classes;
    }

    private static FletConstructor IndexInto(ByteSource source, FletConstructor[] constructors, long offset)
    {
        int index = source.Index();
        if ((uint)index >= (uint)constructors.Length)
            throw new FletBytecodeFormatException(Malformed, $"constructor {index} of {constructors.Length}.", offset);
        return constructors[index];
    }

    private FletEnumDefinition[] ReadEnums(ByteSource source)
    {
        int count = source.Count();
        FletEnumDefinition[] enums = new FletEnumDefinition[count];
        for (int index = 0; index < count; index++)
        {
            int id = source.Index();
            string name = Str(source);
            FletEnumVariantDefinition[] variants = new FletEnumVariantDefinition[source.Count()];
            for (int variant = 0; variant < variants.Length; variant++)
            {
                string variantName = Str(source);
                string[] payload = Strings(source);
                string[]? runtimePayload = null;
                int runtimeCount = source.CountPlusOne();
                if (runtimeCount >= 0)
                {
                    runtimePayload = new string[runtimeCount];
                    for (int item = 0; item < runtimeCount; item++)
                        runtimePayload[item] = Str(source);
                }
                variants[variant] = new FletEnumVariantDefinition(variantName, payload)
                {
                    RuntimePayloadTypes = runtimePayload
                };
            }
            enums[index] = new FletEnumDefinition(id, name, variants);
        }
        return enums;
    }

    private FletRecordDefinition[] ReadRecords(ByteSource source)
    {
        int count = source.Count();
        FletRecordDefinition[] records = new FletRecordDefinition[count];
        for (int index = 0; index < count; index++)
        {
            int id = source.Index();
            string name = Str(source);
            string key = Str(source);
            FletRecordFieldDefinition[] fields = new FletRecordFieldDefinition[source.Count()];
            for (int field = 0; field < fields.Length; field++)
            {
                string fieldName = Str(source);
                string type = Str(source);
                fields[field] = new FletRecordFieldDefinition(fieldName, type) { RuntimeTypeName = OptStr(source) };
            }
            records[index] = new FletRecordDefinition(id, name, key, fields);
        }
        return records;
    }

    private FletEventHandler[] ReadEvents(ByteSource source)
    {
        int count = source.Count();
        FletEventHandler[] events = new FletEventHandler[count];
        for (int index = 0; index < count; index++)
        {
            string name = Str(source);
            int functionId = source.Index();
            int parameterCount = source.Index();
            int sourceIndex = SourceIndex(source);
            TextSpan span = Span(source, sourceIndex);
            events[index] = new FletEventHandler(name, functionId, parameterCount, span, sourceIndex);
        }
        return events;
    }

    private FletLocalVariableInfo[] Locals(ByteSource source, int instructionCount)
    {
        FletLocalVariableInfo[] locals = new FletLocalVariableInfo[source.Count()];
        for (int index = 0; index < locals.Length; index++)
        {
            string name = Str(source);
            int slot = source.Index();
            byte flags = Flags(source, 0b11);
            string? type = OptStr(source);
            long offset = source.Offset;
            int start = source.Index();
            int end = source.Index();
            if (start > end || end > instructionCount)
                throw new FletBytecodeFormatException(Malformed, $"a local's range {start}..{end} is not in the code.", offset);
            locals[index] = new FletLocalVariableInfo(name, slot, (flags & 1) != 0, type, (flags & 2) != 0, start, end);
        }
        return locals;
    }

    private FletDebugInfo ReadDebug(ByteSource source, int instructionCount, int functionCount, int globalCount)
    {
        FletSequencePoint[] sequencePoints = new FletSequencePoint[source.Count()];
        for (int index = 0; index < sequencePoints.Length; index++)
        {
            int instruction = InstructionIndex(source, instructionCount);
            sequencePoints[index] = new FletSequencePoint(instruction, SourceIndex(source), source.Index(), source.Index());
        }
        FletValuePoint[] valuePoints = new FletValuePoint[source.Count()];
        for (int index = 0; index < valuePoints.Length; index++)
        {
            int instruction = InstructionIndex(source, instructionCount);
            int sourceIndex = SourceIndex(source);
            int line = source.Index();
            string? name = OptStr(source);
            FletValuePointKind kind = Tag(source, FletBytecodeFile.ValuePointByTag, "value point");
            long offset = source.Offset;
            int result = source.Int();
            if (result < -1 || result >= instructionCount)
                throw new FletBytecodeFormatException(Malformed, $"instruction {result} of {instructionCount}.", offset);
            valuePoints[index] = new FletValuePoint(instruction, sourceIndex, line, name, kind, result);
        }
        FletLocalVariableInfo[] moduleLocals = Locals(source, instructionCount);
        long functionsOffset = source.Offset;
        if (source.Count() != functionCount)
            throw new FletBytecodeFormatException(Malformed, "the debug information counts other functions.", functionsOffset);
        IReadOnlyList<FletLocalVariableInfo>[] functionLocals = new IReadOnlyList<FletLocalVariableInfo>[functionCount];
        IReadOnlyList<string?>[] upvalueNames = new IReadOnlyList<string?>[functionCount];
        for (int function = 0; function < functionCount; function++)
        {
            functionLocals[function] = Locals(source, instructionCount);
            string?[] names = new string?[source.Count()];
            for (int index = 0; index < names.Length; index++)
                names[index] = OptStr(source);
            upvalueNames[function] = names;
        }
        long globalsOffset = source.Offset;
        if (source.Count() != globalCount)
            throw new FletBytecodeFormatException(Malformed, "the debug information counts other globals.", globalsOffset);
        string?[] globalTypes = new string?[globalCount];
        int[] declarations = new int[globalCount];
        for (int slot = 0; slot < globalCount; slot++)
        {
            globalTypes[slot] = OptStr(source);
            declarations[slot] = source.Index();
        }
        source.ExpectEnd();
        return new FletDebugInfo(
            sequencePoints, moduleLocals, functionLocals, upvalueNames, instructionCount, globalTypes, declarations,
            valuePoints);
    }

    private static int InstructionIndex(ByteSource source, int instructionCount)
    {
        long offset = source.Offset;
        int index = source.Index();
        if (index >= instructionCount)
            throw new FletBytecodeFormatException(Malformed, $"instruction {index} of {instructionCount}.", offset);
        return index;
    }
}

/// <summary>A bounded window on the file's bytes. Every read checks the bound; nothing reads past it.</summary>
internal sealed class ByteSource(byte[] data, int start, int end)
{
    private int _position = start;

    public long Offset => _position;

    public bool AtEnd => _position >= end;

    internal int Remaining => end - _position;

    private FletBytecodeFormatException Truncated() =>
        new("FLET6001", "the file ends in the middle of a value.", _position);

    public void Skip(int count)
    {
        if (count > Remaining)
            throw Truncated();
        _position += count;
    }

    public ByteSource Slice(int length)
    {
        if (length > Remaining)
            throw Truncated();
        ByteSource slice = new(data, _position, _position + length);
        _position += length;
        return slice;
    }

    public void ExpectEnd()
    {
        if (!AtEnd)
            throw new FletBytecodeFormatException("FLET6001", $"{Remaining} unread byte(s) at the end of a section.", _position);
    }

    public byte Byte()
    {
        if (Remaining < 1)
            throw Truncated();
        return data[_position++];
    }

    public bool Bool()
    {
        long offset = _position;
        return Byte() switch
        {
            0 => false,
            1 => true,
            var other => throw new FletBytecodeFormatException("FLET6001", $"a boolean byte of {other}.", offset)
        };
    }

    public ushort UInt16()
    {
        if (Remaining < 2)
            throw Truncated();
        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(_position, 2));
        _position += 2;
        return value;
    }

    public uint UInt32()
    {
        if (Remaining < 4)
            throw Truncated();
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(_position, 4));
        _position += 4;
        return value;
    }

    public double Double()
    {
        if (Remaining < 8)
            throw Truncated();
        long bits = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(_position, 8));
        _position += 8;
        return BitConverter.Int64BitsToDouble(bits);
    }

    public ulong ULong()
    {
        long offset = _position;
        ulong value = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            byte next = Byte();
            if (shift == 63 && next > 1)
                break;
            value |= (ulong)(next & 0x7F) << shift;
            if ((next & 0x80) == 0)
            {
                // The shortest form only: one value, one encoding.
                if (next == 0 && shift > 0)
                    throw new FletBytecodeFormatException("FLET6001", "an integer with a needless trailing byte.", offset);
                return value;
            }
        }
        throw new FletBytecodeFormatException("FLET6001", "an integer longer than 64 bits.", offset);
    }

    public long Long()
    {
        ulong raw = ULong();
        return (long)(raw >> 1) ^ -(long)(raw & 1);
    }

    /// <summary>An index or a size, at most <see cref="int.MaxValue"/>.</summary>
    public int Index()
    {
        long offset = _position;
        ulong value = ULong();
        if (value > int.MaxValue)
            throw new FletBytecodeFormatException("FLET6001", $"{value} is too large for an index.", offset);
        return (int)value;
    }

    /// <summary>A signed operand, within <see cref="int"/>.</summary>
    public int Int()
    {
        long offset = _position;
        long value = Long();
        if (value is < int.MinValue or > int.MaxValue)
            throw new FletBytecodeFormatException("FLET6001", $"{value} is too large for an operand.", offset);
        return (int)value;
    }

    /// <summary>
    /// A count of items still to read. Each item takes at least one byte, so a count above the bytes left is a lie
    /// told to make the reader allocate: refused before anything is allocated.
    /// </summary>
    public int Count()
    {
        long offset = _position;
        int count = Index();
        if (count > Remaining)
            throw new FletBytecodeFormatException("FLET6001", $"a count of {count} with {Remaining} byte(s) left.", offset);
        return count;
    }

    /// <summary>A count written plus one, 0 standing for "absent": returns -1 for absent.</summary>
    public int CountPlusOne()
    {
        long offset = _position;
        int raw = Index();
        if (raw == 0)
            return -1;
        if (raw - 1 > Remaining)
            throw new FletBytecodeFormatException("FLET6001", $"a count of {raw - 1} with {Remaining} byte(s) left.", offset);
        return raw - 1;
    }

    public string Utf8()
    {
        long offset = _position;
        int length = Index();
        if (length > Remaining)
            throw Truncated();
        try
        {
            string value = StrictUtf8.GetString(data, _position, length);
            _position += length;
            return value;
        }
        catch (DecoderFallbackException)
        {
            throw new FletBytecodeFormatException("FLET6001", "a string that is not valid UTF-8.", offset);
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
}
