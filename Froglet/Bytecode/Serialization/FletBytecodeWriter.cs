using System.Buffers.Binary;
using System.Text;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Bytecode.Serialization;

/// <summary>Writes one module in the layout <see cref="FletBytecodeReader"/> reads; see FROGLET_SPEC.md §15.9.</summary>
internal sealed class FletBytecodeWriter(BytecodeModule module, FletHost host, FletBytecodeWriteOptions options)
{
    private readonly List<string> _strings = [];
    private readonly Dictionary<string, int> _stringIds = new(StringComparer.Ordinal);
    private readonly List<string> _natives = [];
    private readonly Dictionary<int, int> _nativeIds = [];
    private readonly List<bool> _nativeIsGlobal = [];

    public byte[] Write()
    {
        // A Java extern binds no library of this machine: it travels, as a method of a class the JVM loads.
        if (module.Externs.Any(external => external.ForeignLanguage != Compilation.Foreign.FletForeignLanguages.Java))
        {
            throw new FletBytecodeFormatException(
                "FLET6004",
                $"the module declares {module.Externs.Count} extern function(s) ('{module.Externs[0].Name}'): an extern " +
                "binds a native library of the machine it was compiled on, so it cannot travel in a bytecode file.");
        }

        // The sections that name strings are built first, so that the string table, written first, is complete.
        byte[] sources = Section(WriteSources);
        byte[] constants = Section(WriteConstants);
        byte[] code = Section(WriteCode);
        byte[] natives = Section(WriteNatives);
        byte[] globals = Section(WriteGlobals);
        byte[] functions = Section(WriteFunctions);
        byte[] classes = Section(WriteClasses);
        byte[] enums = Section(WriteEnums);
        byte[] records = Section(WriteRecords);
        byte[] events = Section(WriteEvents);
        byte[]? debug = options.Strip ? null : Section(WriteDebug);
        byte[]? package = options.Package is null ? null : Section(WritePackage);
        byte[]? localTypes = module.Functions.Any(function => function.LocalTypeNames is { Count: > 0 })
            ? Section(WriteLocalTypes)
            : null;
        byte[]? javaExterns = module.Externs.Count > 0 ? Section(WriteJavaExterns) : null;
        byte[] strings = Section(WriteStrings);

        ByteSink file = new();
        file.Bytes(FletBytecodeFile.Magic);
        file.UInt16((ushort)FletBytecodeFile.FormatMajor);
        file.UInt16((ushort)FletBytecodeFile.FormatMinor);
        uint flags = options.Strip ? 0u : FletBytecodeFile.FlagHasDebugInfo | FletBytecodeFile.FlagHasSourceText;
        file.UInt32(flags);
        file.Section(FletBytecodeFile.SectionStrings, strings);
        file.Section(FletBytecodeFile.SectionSources, sources);
        file.Section(FletBytecodeFile.SectionNatives, natives);
        file.Section(FletBytecodeFile.SectionConstants, constants);
        file.Section(FletBytecodeFile.SectionCode, code);
        file.Section(FletBytecodeFile.SectionGlobals, globals);
        file.Section(FletBytecodeFile.SectionFunctions, functions);
        file.Section(FletBytecodeFile.SectionClasses, classes);
        file.Section(FletBytecodeFile.SectionEnums, enums);
        file.Section(FletBytecodeFile.SectionRecords, records);
        file.Section(FletBytecodeFile.SectionEvents, events);
        if (debug is not null)
            file.Section(FletBytecodeFile.SectionDebug, debug);
        if (package is not null)
            file.Section(FletBytecodeFile.SectionPackage, package);
        if (localTypes is not null)
            file.Section(FletBytecodeFile.SectionLocalTypes, localTypes);
        if (javaExterns is not null)
            file.Section(FletBytecodeFile.SectionJavaExterns, javaExterns);
        return file.ToArray();
    }

    private void WritePackage(ByteSink sink)
    {
        FletPackageExports exports = options.Package!;
        sink.UInt(FletPackageExports.Layout);
        Str(sink, exports.Package);
        sink.UInt(exports.Modules.Count);
        foreach (string name in exports.Modules)
            Str(sink, name);
        sink.UInt(exports.Functions.Count);
        foreach (FletPackageExport function in exports.Functions)
        {
            if ((uint)function.FunctionId >= (uint)module.Functions.Count)
                throw new InvalidOperationException($"The export '{function.Name}' names function {function.FunctionId} of {module.Functions.Count}.");
            Str(sink, function.Module);
            Str(sink, function.Name);
            sink.UInt(function.FunctionId);
        }
        sink.UInt(exports.Types.Count);
        foreach (string type in exports.Types)
            Str(sink, type);
    }

    /// <summary>
    /// The layout, then for each function its count of typed slots plus one (0: none known), then each slot in
    /// ascending order with its type.
    /// </summary>
    private void WriteJavaExterns(ByteSink sink)
    {
        sink.UInt(FletBytecodeFile.JavaExternsLayout);
        sink.UInt(module.Externs.Count);
        foreach (FletExternFunction external in module.Externs)
        {
            Str(sink, external.ForeignOwner!.Replace('.', '/'));
            Str(sink, external.ForeignMethod!);
            Str(sink, external.ForeignDescriptor
                ?? Compilation.Foreign.FletForeignLanguages.JavaDescriptor(external.Parameters, external.ReturnType));
        }
    }

    private void WriteLocalTypes(ByteSink sink)
    {
        sink.UInt(FletBytecodeFile.LocalTypesLayout);
        sink.UInt(module.Functions.Count);
        foreach (FletFunction function in module.Functions)
        {
            if (function.LocalTypeNames is null)
            {
                sink.UInt(0);
                continue;
            }
            sink.UInt(function.LocalTypeNames.Count + 1);
            foreach (KeyValuePair<int, string> local in function.LocalTypeNames.OrderBy(pair => pair.Key))
            {
                if ((uint)local.Key >= (uint)function.LocalCount)
                    throw new InvalidOperationException($"Function '{function.Name}' types local {local.Key} of {function.LocalCount}.");
                sink.UInt(local.Key);
                Str(sink, local.Value);
            }
        }
    }

    private static byte[] Section(Action<ByteSink> write)
    {
        ByteSink sink = new();
        write(sink);
        return sink.ToArray();
    }

    private int StringId(string value)
    {
        if (_stringIds.TryGetValue(value, out int id))
            return id;
        id = _strings.Count;
        _strings.Add(value);
        _stringIds.Add(value, id);
        return id;
    }

    private void Str(ByteSink sink, string value) => sink.UInt(StringId(value));

    /// <summary>A string that may be null: 0 is null, otherwise its id plus one.</summary>
    private void OptStr(ByteSink sink, string? value) => sink.UInt(value is null ? 0 : StringId(value) + 1);

    private void WriteStrings(ByteSink sink)
    {
        sink.UInt(_strings.Count);
        foreach (string value in _strings)
            sink.Utf8(value);
    }

    private void WriteSources(ByteSink sink)
    {
        sink.UInt(module.Sources.Count);
        foreach (SourceText source in module.Sources)
        {
            Str(sink, MapPath(source.FilePath));
            if (options.Strip)
                continue;
            sink.Utf8(source.GetText(new TextSpan(0, source.Length)));
        }
    }

    private string MapPath(string path)
    {
        if (options.SourceRoot is not { } root || path.StartsWith('<'))
            return path;
        // Already relative (a file read back and written again): left as it is, so that writing is idempotent.
        if (!Path.IsPathRooted(path))
            return path.Replace('\\', '/');
        try
        {
            string full = Path.GetFullPath(path);
            string relative = Path.GetRelativePath(Path.GetFullPath(root), full);
            if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                Path.IsPathRooted(relative))
                return Path.GetFileName(full);
            return relative.Replace(Path.DirectorySeparatorChar, '/');
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Path.GetFileName(path);
        }
    }

    private int NativeIndex(int hostId)
    {
        if (_nativeIds.TryGetValue(hostId, out int index))
            return index;
        NativeFunctionDescriptor function = host.GetFunction(hostId);
        index = _natives.Count;
        _natives.Add(function.QualifiedName);
        _nativeIsGlobal.Add(function.IsGlobalValue);
        _nativeIds.Add(hostId, index);
        return index;
    }

    private void WriteNatives(ByteSink sink)
    {
        sink.UInt(_natives.Count);
        for (int index = 0; index < _natives.Count; index++)
        {
            Str(sink, _natives[index]);
            sink.Byte(_nativeIsGlobal[index] ? (byte)1 : (byte)0);
        }
    }

    private void WriteConstants(ByteSink sink)
    {
        sink.UInt(module.Constants.Count);
        foreach (FletValue value in module.Constants)
            Constant(sink, value);
    }

    private void Constant(ByteSink sink, FletValue value)
    {
        switch (value.Kind)
        {
            case FletValueKind.Null:
                sink.Byte(FletBytecodeFile.ConstantNull);
                break;
            case FletValueKind.Bool:
                sink.Byte(value.AsBoolean() ? FletBytecodeFile.ConstantTrue : FletBytecodeFile.ConstantFalse);
                break;
            case FletValueKind.Integer:
                sink.Byte(FletBytecodeFile.ConstantInteger);
                sink.Int(value.AsInteger());
                break;
            case FletValueKind.Float:
                sink.Byte(FletBytecodeFile.ConstantFloat);
                sink.Double(value.AsFloat());
                break;
            case FletValueKind.String:
                sink.Byte(FletBytecodeFile.ConstantString);
                Str(sink, value.AsString());
                break;
            case FletValueKind.Length:
                Length length = value.AsLength();
                sink.Byte(FletBytecodeFile.ConstantLength);
                sink.Double(length.Value);
                sink.UInt(FletBytecodeFile.TagOf(FletBytecodeFile.LengthUnitByTag, length.Unit));
                break;
            case FletValueKind.LengthUnit:
                sink.Byte(FletBytecodeFile.ConstantLengthUnit);
                sink.UInt(FletBytecodeFile.TagOf(FletBytecodeFile.LengthUnitByTag, value.AsLengthUnit()));
                break;
            default:
                throw new FletBytecodeFormatException(
                    "FLET6004", $"a constant of kind {value.Kind} cannot be written: the compiler never emits one.");
        }
    }

    private void WriteCode(ByteSink sink)
    {
        sink.UInt(module.Instructions.Count);
        foreach (Instruction instruction in module.Instructions)
        {
            sink.UInt(FletBytecodeFile.TagOf(FletBytecodeFile.OpCodeByTag, instruction.OpCode));
            int operand = instruction.OpCode switch
            {
                OpCode.CallNative => NativeIndex(instruction.Operand),
                OpCode.CreateCollection =>
                    FletBytecodeFile.TagOf(FletBytecodeFile.ValueKindByTag, (FletValueKind)instruction.Operand),
                _ => instruction.Operand
            };
            sink.Int(operand);
            sink.Int(instruction.Operand2);
            sink.UInt(instruction.SourceIndex);
            Span(sink, instruction.Span);
        }
    }

    private void Span(ByteSink sink, TextSpan span)
    {
        if (options.Strip)
            return;
        sink.UInt(span.Start);
        sink.UInt(span.Length);
    }

    private void WriteGlobals(ByteSink sink)
    {
        sink.UInt(module.GlobalNames.Count);
        foreach (string name in module.GlobalNames)
            Str(sink, name);
        sink.UInt(module.ExportedGlobals.Count);
        foreach (FletExportedGlobal global in module.ExportedGlobals)
        {
            Str(sink, global.Name);
            sink.UInt(global.Slot);
            OptStr(sink, global.TypeName);
        }
    }

    private void Parameters(ByteSink sink, IReadOnlyList<FletParameterInfo> parameters)
    {
        sink.UInt(parameters.Count);
        foreach (FletParameterInfo parameter in parameters)
        {
            Str(sink, parameter.Name);
            OptStr(sink, parameter.TypeName);
            OptStr(sink, parameter.RuntimeTypeName);
            sink.Byte(parameter.IsReference ? (byte)1 : (byte)0);
        }
    }

    private void WriteFunctions(ByteSink sink)
    {
        sink.UInt(module.Functions.Count);
        foreach (FletFunction function in module.Functions)
        {
            Str(sink, function.Name);
            sink.UInt(function.EntryPoint);
            Parameters(sink, function.Parameters);
            sink.UInt(function.LocalCount);
            OptStr(sink, function.ReturnTypeName);
            OptStr(sink, function.RuntimeReturnTypeName);
            sink.UInt(function.CapturedLocals.Count);
            foreach (int slot in function.CapturedLocals)
                sink.UInt(slot);
            sink.UInt(function.Captures.Count);
            foreach (FletCapture capture in function.Captures)
            {
                sink.UInt(FletBytecodeFile.TagOf(FletBytecodeFile.CaptureSourceByTag, capture.Source));
                sink.UInt(capture.Slot);
            }
            // Counts plus one, so that 0 keeps "absent" apart from "empty".
            if (function.CellTypeNames is null)
            {
                sink.UInt(0);
            }
            else
            {
                sink.UInt(function.CellTypeNames.Count + 1);
                foreach (KeyValuePair<int, string> cell in function.CellTypeNames.OrderBy(pair => pair.Key))
                {
                    sink.UInt(cell.Key);
                    Str(sink, cell.Value);
                }
            }
            if (function.CaptureTypeNames is null)
            {
                sink.UInt(0);
            }
            else
            {
                sink.UInt(function.CaptureTypeNames.Count + 1);
                foreach (string? name in function.CaptureTypeNames)
                    OptStr(sink, name);
            }
        }
    }

    private void Method(ByteSink sink, FletMethod method)
    {
        Str(sink, method.Name);
        Str(sink, method.SourceName);
        sink.Int(method.FunctionId);
        sink.UInt(method.ParameterCount);
        OptStr(sink, method.ReturnTypeName);
        OptStr(sink, method.RuntimeReturnTypeName);
        sink.Byte(method.IsAbstract ? (byte)1 : (byte)0);
    }

    private void WriteClasses(ByteSink sink)
    {
        sink.UInt(module.Classes.Count);
        foreach (FletClass definition in module.Classes)
        {
            sink.UInt(definition.Id);
            Str(sink, definition.Name);
            sink.Byte((byte)((definition.IsAbstract ? 1 : 0) | (definition.IsInterface ? 2 : 0) |
                              (definition.IsStruct ? 4 : 0) | (definition.IsExported ? 8 : 0)));
            sink.UInt(definition.BaseClassId is { } baseId ? baseId + 1 : 0);
            Strings(sink, definition.InterfaceNames);
            sink.UInt(definition.CompatibleClassIds.Count);
            foreach (int id in definition.CompatibleClassIds)
                sink.UInt(id);
            Strings(sink, definition.AssignableTypeNames);
            sink.UInt(definition.Fields.Count);
            foreach (FletField field in definition.Fields)
            {
                Str(sink, field.Name);
                OptStr(sink, field.TypeName);
                OptStr(sink, field.RuntimeTypeName);
                sink.Byte((byte)((field.IsConst ? 1 : 0) | (field.IsReadOnly ? 2 : 0) | (field.IsPrivate ? 4 : 0)));
                sink.UInt(FletBytecodeFile.TagOf(FletBytecodeFile.FieldDefaultByTag, field.DefaultKind));
                Constant(sink, field.DefaultValue);
            }
            sink.UInt(definition.StaticFields.Count);
            foreach (FletStaticField field in definition.StaticFields)
            {
                Str(sink, field.Name);
                OptStr(sink, field.TypeName);
                OptStr(sink, field.RuntimeTypeName);
                sink.Byte((byte)((field.IsConst ? 1 : 0) | (field.IsReadOnly ? 2 : 0) | (field.IsPrivate ? 4 : 0)));
                sink.UInt(field.GlobalSlot);
            }
            sink.UInt(definition.Constructors.Count);
            foreach (FletConstructor constructor in definition.Constructors)
                Constructor(sink, constructor);
            // Constructor: 0 none, 1 then an index into Constructors, 2 then one outside the list.
            int index = definition.Constructor is null ? -1 : IndexOf(definition.Constructors, definition.Constructor);
            if (definition.Constructor is null)
            {
                sink.UInt(0);
            }
            else if (index >= 0)
            {
                sink.UInt(1);
                sink.UInt(index);
            }
            else
            {
                sink.UInt(2);
                Constructor(sink, definition.Constructor);
            }
            sink.UInt(definition.Methods.Count);
            foreach (FletMethod method in definition.Methods)
                Method(sink, method);
            sink.UInt(definition.StaticMethods.Count);
            foreach (FletMethod method in definition.StaticMethods)
                Method(sink, method);
        }
    }

    private void Constructor(ByteSink sink, FletConstructor constructor)
    {
        sink.UInt(constructor.FunctionId);
        Parameters(sink, constructor.Parameters);
        OptStr(sink, constructor.Name);
    }

    private static int IndexOf(IReadOnlyList<FletConstructor> constructors, FletConstructor constructor)
    {
        for (int index = 0; index < constructors.Count; index++)
        {
            if (ReferenceEquals(constructors[index], constructor))
                return index;
        }
        return -1;
    }

    private void Strings(ByteSink sink, IReadOnlyList<string> values)
    {
        sink.UInt(values.Count);
        foreach (string value in values)
            Str(sink, value);
    }

    private void WriteEnums(ByteSink sink)
    {
        sink.UInt(module.Enums.Count);
        foreach (FletEnumDefinition definition in module.Enums)
        {
            sink.UInt(definition.Id);
            Str(sink, definition.Name);
            sink.UInt(definition.Variants.Count);
            foreach (FletEnumVariantDefinition variant in definition.Variants)
            {
                Str(sink, variant.Name);
                Strings(sink, variant.PayloadTypes);
                if (variant.RuntimePayloadTypes is null)
                {
                    sink.UInt(0);
                }
                else
                {
                    sink.UInt(variant.RuntimePayloadTypes.Count + 1);
                    foreach (string type in variant.RuntimePayloadTypes)
                        Str(sink, type);
                }
            }
        }
    }

    private void WriteRecords(ByteSink sink)
    {
        sink.UInt(module.Records.Count);
        foreach (FletRecordDefinition definition in module.Records)
        {
            sink.UInt(definition.Id);
            Str(sink, definition.Name);
            Str(sink, definition.RuntimeTypeKey);
            sink.UInt(definition.Fields.Count);
            foreach (FletRecordFieldDefinition field in definition.Fields)
            {
                Str(sink, field.Name);
                Str(sink, field.TypeName);
                OptStr(sink, field.RuntimeTypeName);
            }
        }
    }

    private void WriteEvents(ByteSink sink)
    {
        sink.UInt(module.EventHandlers.Count);
        foreach (FletEventHandler handler in module.EventHandlers)
        {
            Str(sink, handler.EventName);
            sink.UInt(handler.FunctionId);
            sink.UInt(handler.ParameterCount);
            sink.UInt(handler.SourceIndex);
            Span(sink, handler.Span);
        }
    }

    private void Locals(ByteSink sink, IReadOnlyList<FletLocalVariableInfo> locals)
    {
        sink.UInt(locals.Count);
        foreach (FletLocalVariableInfo local in locals)
        {
            Str(sink, local.Name);
            sink.UInt(local.Slot);
            sink.Byte((byte)((local.IsGlobalSlot ? 1 : 0) | (local.IsParameter ? 2 : 0)));
            OptStr(sink, local.TypeName);
            sink.UInt(local.StartInstruction);
            sink.UInt(local.EndInstruction);
        }
    }

    private void WriteDebug(ByteSink sink)
    {
        FletDebugInfo debug = module.DebugInfo;
        sink.UInt(debug.SequencePoints.Count);
        foreach (FletSequencePoint point in debug.SequencePoints)
        {
            sink.UInt(point.Instruction);
            sink.UInt(point.SourceIndex);
            sink.UInt(point.Line);
            sink.UInt(point.Column);
        }
        sink.UInt(debug.ValuePoints.Count);
        foreach (FletValuePoint point in debug.ValuePoints)
        {
            sink.UInt(point.Instruction);
            sink.UInt(point.SourceIndex);
            sink.UInt(point.Line);
            OptStr(sink, point.Name);
            sink.UInt(FletBytecodeFile.TagOf(FletBytecodeFile.ValuePointByTag, point.Kind));
            sink.Int(point.ResultInstruction);
        }
        Locals(sink, debug.GetLocals(FletDebugInfo.ModuleInitializer));
        sink.UInt(module.Functions.Count);
        for (int function = 0; function < module.Functions.Count; function++)
        {
            Locals(sink, debug.GetLocals(function));
            IReadOnlyList<string?> upvalues = debug.GetUpvalueNames(function);
            sink.UInt(upvalues.Count);
            foreach (string? name in upvalues)
                OptStr(sink, name);
        }
        sink.UInt(module.GlobalNames.Count);
        for (int slot = 0; slot < module.GlobalNames.Count; slot++)
        {
            OptStr(sink, debug.GetGlobalTypeName(slot));
            sink.UInt(debug.GetGlobalDeclarationInstruction(slot));
        }
    }
}

/// <summary>A growable byte buffer with the file's encodings: LEB128 integers, zigzag for signed ones.</summary>
internal sealed class ByteSink
{
    private byte[] _buffer = new byte[256];
    private int _length;

    private Span<byte> Reserve(int count)
    {
        if (_length + count > _buffer.Length)
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + count));
        Span<byte> span = _buffer.AsSpan(_length, count);
        _length += count;
        return span;
    }

    public void Byte(byte value) => Reserve(1)[0] = value;

    public void Bytes(ReadOnlySpan<byte> value) => value.CopyTo(Reserve(value.Length));

    public void UInt16(ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Reserve(2), value);

    public void UInt32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Reserve(4), value);

    public void Double(double value) =>
        BinaryPrimitives.WriteInt64LittleEndian(Reserve(8), BitConverter.DoubleToInt64Bits(value));

    /// <summary>A count, index or offset: never negative.</summary>
    public void UInt(int value)
    {
        if (value < 0)
            throw new InvalidOperationException($"A count or index of the module is negative ({value}).");
        ULong((ulong)value);
    }

    public void ULong(ulong value)
    {
        while (value >= 0x80)
        {
            Byte((byte)(value | 0x80));
            value >>= 7;
        }
        Byte((byte)value);
    }

    public void Int(long value) => ULong((ulong)((value << 1) ^ (value >> 63)));

    public void Utf8(string value)
    {
        int count = Encoding.UTF8.GetByteCount(value);
        UInt(count);
        Encoding.UTF8.GetBytes(value, Reserve(count));
    }

    public void Section(byte tag, byte[] payload)
    {
        Byte(tag);
        UInt(payload.Length);
        Bytes(payload);
    }

    public byte[] ToArray() => _buffer.AsSpan(0, _length).ToArray();
}
