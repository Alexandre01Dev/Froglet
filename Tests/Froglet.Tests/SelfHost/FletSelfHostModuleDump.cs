using System.Globalization;
using System.Reflection;
using System.Text;
using Froglet.Bytecode;
using Froglet.Diagnostics;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Tests.SelfHost;

/// <summary>
/// The canonical text of a compiled <see cref="BytecodeModule"/>, which both compilers write (the Froglet side is
/// Tools/FletSelfHost/Dump/ModuleDump.flet) and which <see cref="Read"/> turns back into a module the virtual machine
/// runs. Every field the module carries is written, the debug information's private tables included, in the order
/// the module holds them. One item per line, tagged by its first word; strings are quoted as
/// <see cref="FletSelfHostDump.Quote"/> does, null is <c>~</c>, a Bool is 1 or 0, a list is preceded by its count.
/// The reader takes the text as a stream of words and checks every tag.
/// </summary>
internal static class FletSelfHostModuleDump
{
    public const string Null = "~";

    /// <summary>The module (or <c>nomodule</c>), then one line per diagnostic.</summary>
    public static string Write(BytecodeModule? module, IReadOnlyList<Diagnostic> diagnostics)
    {
        Writer writer = new();
        if (module is null)
            writer.Line("nomodule");
        else
            writer.Module(module);
        writer.Line($"diagnostics {diagnostics.Count}");
        foreach (Diagnostic diagnostic in diagnostics)
        {
            writer.Line($"diag {diagnostic.Code} {diagnostic.Severity} {diagnostic.Span.Start} {diagnostic.Span.Length} " +
                        $"{diagnostic.Position.Line}:{diagnostic.Position.Column} {Q(diagnostic.FilePath)} " +
                        $"{Q(diagnostic.Message)}");
        }
        return writer.ToString();
    }

    private static string Q(string? text) => text is null ? Null : FletSelfHostDump.Quote(text);

    private static string B(bool value) => value ? "1" : "0";

    private static string I(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string F(double value) => FletSelfHostDump.FormatFloat(value);

    private sealed class Writer
    {
        private readonly StringBuilder _builder = new();

        public override string ToString() => _builder.ToString();

        public void Line(string text) => _builder.Append(text).Append('\n');

        public void Module(BytecodeModule module)
        {
            Line($"module sources {module.Sources.Count}");
            foreach (SourceText source in module.Sources)
                Line($"source {Q(source.FilePath)} {Q(source.ToString())}");

            Line($"constants {module.Constants.Count}");
            foreach (FletValue constant in module.Constants)
                Line("const " + Value(constant));

            Line($"instructions {module.Instructions.Count}");
            foreach (Instruction instruction in module.Instructions)
            {
                Line($"i {instruction.OpCode} {I(instruction.Operand)} {I(instruction.Operand2)} {I(instruction.Span.Start)} " +
                     $"{I(instruction.Span.Length)} {I(instruction.SourceIndex)}");
            }

            Line($"globals {module.GlobalNames.Count}");
            foreach (string name in module.GlobalNames)
                Line($"global {Q(name)}");

            Line($"exported {module.ExportedGlobals.Count}");
            foreach (FletExportedGlobal exported in module.ExportedGlobals)
                Line($"export {Q(exported.Name)} {I(exported.Slot)} {Q(exported.TypeName)}");

            Line($"functions {module.Functions.Count}");
            foreach (FletFunction function in module.Functions)
                Function(function);

            Line($"classes {module.Classes.Count}");
            foreach (FletClass type in module.Classes)
                Class(type);

            Line($"enums {module.Enums.Count}");
            foreach (FletEnumDefinition definition in module.Enums)
            {
                Line($"enum {I(definition.Id)} {Q(definition.Name)} {definition.Variants.Count}");
                foreach (FletEnumVariantDefinition variant in definition.Variants)
                {
                    Line($"variant {Q(variant.Name)} {StringList(variant.PayloadTypes)} " +
                         (variant.RuntimePayloadTypes is null ? Null : StringList(variant.RuntimePayloadTypes)));
                }
            }

            Line($"records {module.Records.Count}");
            foreach (FletRecordDefinition record in module.Records)
            {
                Line($"record {I(record.Id)} {Q(record.Name)} {Q(record.RuntimeTypeKey)} {record.Fields.Count}");
                foreach (FletRecordFieldDefinition field in record.Fields)
                    Line($"rfield {Q(field.Name)} {Q(field.TypeName)} {Q(field.RuntimeTypeName)}");
            }

            Line($"handlers {module.EventHandlers.Count}");
            foreach (FletEventHandler handler in module.EventHandlers)
            {
                Line($"handler {Q(handler.EventName)} {I(handler.FunctionId)} {I(handler.ParameterCount)} " +
                     $"{I(handler.Span.Start)} {I(handler.Span.Length)} {I(handler.SourceIndex)}");
            }

            Line($"externs {module.Externs.Count}");
            foreach (FletExternFunction extern_ in module.Externs)
            {
                Line($"extern {Q(extern_.Name)} {Q(extern_.Library)} {Q(extern_.Symbol)} {I(extern_.SourceIndex)} " +
                     $"{I(extern_.Span.Start)} {I(extern_.Span.Length)} {Q(extern_.FreeSymbol)} {Q(extern_.ForeignLanguage)} " +
                     $"{Q(extern_.ForeignOwner)} {Q(extern_.ForeignMethod)} {StringList(extern_.ParameterNames)}");
                Line("ereturn " + ExternType(extern_.ReturnType));
                Line($"eparams {extern_.Parameters.Count}");
                foreach (FletExternType parameter in extern_.Parameters)
                    Line("eparam " + ExternType(parameter));
            }

            Debug(module.DebugInfo);
        }

        private void Function(FletFunction function)
        {
            Line($"function {Q(function.Name)} {I(function.EntryPoint)} {I(function.LocalCount)} {Q(function.ReturnTypeName)} " +
                 $"{Q(function.RuntimeReturnTypeName)} {function.Parameters.Count}");
            foreach (FletParameterInfo parameter in function.Parameters)
                Parameter(parameter);
            Line("captured " + IntList(function.CapturedLocals));
            Line($"captures {function.Captures.Count}");
            foreach (FletCapture capture in function.Captures)
                Line($"capture {capture.Source} {I(capture.Slot)}");
            if (function.CellTypeNames is null)
            {
                Line("celltypes " + Null);
            }
            else
            {
                Line($"celltypes {function.CellTypeNames.Count}");
                foreach (KeyValuePair<int, string> entry in function.CellTypeNames)
                    Line($"celltype {I(entry.Key)} {Q(entry.Value)}");
            }
            if (function.CaptureTypeNames is null)
            {
                Line("capturetypes " + Null);
            }
            else
            {
                Line($"capturetypes {function.CaptureTypeNames.Count}");
                foreach (string? name in function.CaptureTypeNames)
                    Line($"capturetype {Q(name)}");
            }
        }

        private void Parameter(FletParameterInfo parameter) =>
            Line($"param {Q(parameter.Name)} {Q(parameter.TypeName)} {B(parameter.IsReference)} {Q(parameter.RuntimeTypeName)}");

        private void Class(FletClass type)
        {
            Line($"class {I(type.Id)} {Q(type.Name)} {B(type.IsAbstract)} {B(type.IsInterface)} {B(type.IsStruct)} " +
                 $"{(type.BaseClassId is int baseId ? I(baseId) : Null)} {B(type.IsExported)}");
            Line("interfaces " + StringList(type.InterfaceNames));
            Line("compatible " + IntList(type.CompatibleClassIds));
            Line("assignable " + StringList(type.AssignableTypeNames));
            Line($"fields {type.Fields.Count}");
            foreach (FletField field in type.Fields)
            {
                Line($"field {Q(field.Name)} {Q(field.TypeName)} {B(field.IsConst)} {B(field.IsReadOnly)} {B(field.IsPrivate)} " +
                     $"{field.DefaultKind} {Q(field.RuntimeTypeName)} {Value(field.DefaultValue)}");
            }
            Line($"staticfields {type.StaticFields.Count}");
            foreach (FletStaticField field in type.StaticFields)
            {
                Line($"sfield {Q(field.Name)} {Q(field.TypeName)} {B(field.IsConst)} {B(field.IsReadOnly)} {B(field.IsPrivate)} " +
                     $"{I(field.GlobalSlot)} {Q(field.RuntimeTypeName)}");
            }
            if (type.Constructor is null)
                Line("ctor " + Null);
            else
                Constructor("ctor", type.Constructor);
            Line($"ctors {type.Constructors.Count}");
            foreach (FletConstructor constructor in type.Constructors)
                Constructor("constructor", constructor);
            Line($"methods {type.Methods.Count}");
            foreach (FletMethod method in type.Methods)
                Method("method", method);
            Line($"staticmethods {type.StaticMethods.Count}");
            foreach (FletMethod method in type.StaticMethods)
                Method("smethod", method);
        }

        private void Constructor(string tag, FletConstructor constructor)
        {
            Line($"{tag} {I(constructor.FunctionId)} {Q(constructor.Name)} {constructor.Parameters.Count}");
            foreach (FletParameterInfo parameter in constructor.Parameters)
                Parameter(parameter);
        }

        private void Method(string tag, FletMethod method) =>
            Line($"{tag} {Q(method.Name)} {I(method.FunctionId)} {I(method.ParameterCount)} {Q(method.ReturnTypeName)} " +
                 $"{B(method.IsAbstract)} {Q(method.RuntimeReturnTypeName)} {Q(method.SourceName)}");

        private void Debug(FletDebugInfo debug)
        {
            Line($"debug sequence {debug.SequencePoints.Count}");
            foreach (FletSequencePoint point in debug.SequencePoints)
                Line($"seq {I(point.Instruction)} {I(point.SourceIndex)} {I(point.Line)} {I(point.Column)}");
            Line($"valuepoints {debug.ValuePoints.Count}");
            foreach (FletValuePoint point in debug.ValuePoints)
            {
                Line($"vp {I(point.Instruction)} {I(point.SourceIndex)} {I(point.Line)} {Q(point.Name)} {point.Kind} " +
                     $"{I(point.ResultInstruction)}");
            }
            IReadOnlyList<FletLocalVariableInfo> moduleLocals = Private<IReadOnlyList<FletLocalVariableInfo>>(debug, "_moduleLocals");
            Locals("modulelocals", moduleLocals);
            IReadOnlyList<FletLocalVariableInfo>[] functionLocals =
                Private<IReadOnlyList<FletLocalVariableInfo>[]>(debug, "_functionLocals");
            Line($"functionlocals {functionLocals.Length}");
            foreach (IReadOnlyList<FletLocalVariableInfo> locals in functionLocals)
                Locals("locals", locals);
            IReadOnlyList<string?>[] upvalueNames = Private<IReadOnlyList<string?>[]>(debug, "_upvalueNames");
            Line($"upvaluenames {upvalueNames.Length}");
            foreach (IReadOnlyList<string?> names in upvalueNames)
                Line("upvalues " + NullableStringList(names));
            string?[] globalTypeNames = Private<string?[]>(debug, "_globalTypeNames");
            Line("globaltypes " + NullableStringList(globalTypeNames));
            int[] globalDeclarations = Private<int[]>(debug, "_globalDeclarations");
            Line("globaldeclarations " + IntList(globalDeclarations));
            int[] byInstruction = Private<int[]>(debug, "_sequencePointByInstruction");
            Line($"instructioncount {byInstruction.Length}");
        }

        private void Locals(string tag, IReadOnlyList<FletLocalVariableInfo> locals)
        {
            Line($"{tag} {locals.Count}");
            foreach (FletLocalVariableInfo local in locals)
            {
                Line($"local {Q(local.Name)} {I(local.Slot)} {B(local.IsGlobalSlot)} {Q(local.TypeName)} {B(local.IsParameter)} " +
                     $"{I(local.StartInstruction)} {I(local.EndInstruction)}");
            }
        }

        private static T Private<T>(FletDebugInfo debug, string name) =>
            (T)typeof(FletDebugInfo).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(debug)!;

        private static string StringList(IReadOnlyList<string> items)
        {
            StringBuilder builder = new(I(items.Count));
            foreach (string item in items)
                builder.Append(' ').Append(Q(item));
            return builder.ToString();
        }

        private static string NullableStringList(IReadOnlyList<string?> items)
        {
            StringBuilder builder = new(I(items.Count));
            foreach (string? item in items)
                builder.Append(' ').Append(Q(item));
            return builder.ToString();
        }

        private static string IntList(IReadOnlyList<int> items)
        {
            StringBuilder builder = new(I(items.Count));
            foreach (int item in items)
                builder.Append(' ').Append(I(item));
            return builder.ToString();
        }

        private static string ExternType(FletExternType type)
        {
            StringBuilder builder = new();
            builder.Append(type.Scalar).Append(' ').Append(B(type.IsList)).Append(' ').Append(B(type.IsNullable))
                .Append(' ').Append(B(type.IsReference)).Append(' ').Append(I(type.RecordId)).Append(' ')
                .Append(Q(type.RecordName)).Append(' ').Append(I(type.RecordFields.Count));
            foreach (FletExternScalar field in type.RecordFields)
                builder.Append(' ').Append(field);
            return builder.ToString();
        }

        /// <summary>The constants a compiler puts in a module; any other kind is written as <c>?Kind</c>.</summary>
        private static string Value(FletValue value) => value.Kind switch
        {
            FletValueKind.Null => "null",
            FletValueKind.Bool => "bool " + B(value.AsBoolean()),
            FletValueKind.Integer => "int " + I(value.AsInteger()),
            FletValueKind.Float => "float " + F(value.AsFloat()),
            FletValueKind.String => "string " + Q(value.AsString()),
            FletValueKind.Length => "length " + F(value.AsLength().Value) + " " + value.AsLength().Unit,
            FletValueKind.PersistentList => "plist " + I(value.AsPersistentList().Count),
            FletValueKind.PersistentMap => "pmap " + I(value.AsPersistentMap().Count),
            _ => "?" + value.Kind
        };
    }

    /// <summary>The module <see cref="Write"/> wrote, ready for the virtual machine; null for <c>nomodule</c>.</summary>
    public static BytecodeModule? Read(string text)
    {
        Reader reader = new(text);
        if (reader.TryTag("nomodule"))
            return null;
        return reader.Module();
    }

    private sealed class Reader(string text)
    {
        private int _position;

        public bool TryTag(string tag)
        {
            int saved = _position;
            if (Word() == tag)
                return true;
            _position = saved;
            return false;
        }

        private void Tag(string tag)
        {
            int at = _position;
            string word = Word();
            if (word != tag)
                throw new FormatException($"Expected '{tag}' at {at}, found '{word}'.");
        }

        private string Word()
        {
            while (_position < text.Length && (text[_position] == ' ' || text[_position] == '\n'))
                _position++;
            if (_position >= text.Length)
                throw new FormatException("Unexpected end of the module dump.");
            if (text[_position] == '"')
                throw new FormatException($"Expected a word at {_position}, found a string.");
            int start = _position;
            while (_position < text.Length && text[_position] != ' ' && text[_position] != '\n')
                _position++;
            return text[start.._position];
        }

        private string? String()
        {
            while (_position < text.Length && (text[_position] == ' ' || text[_position] == '\n'))
                _position++;
            if (_position < text.Length && text[_position] != '"')
            {
                string word = Word();
                return word == Null ? null : throw new FormatException($"Expected a string, found '{word}'.");
            }
            _position++;
            StringBuilder builder = new();
            while (text[_position] != '"')
            {
                char c = text[_position++];
                if (c != '\\')
                {
                    builder.Append(c);
                    continue;
                }
                char escaped = text[_position++];
                builder.Append(escaped switch
                {
                    '\\' => '\\',
                    '"' => '"',
                    'r' => '\r',
                    'n' => '\n',
                    't' => '\t',
                    _ => throw new FormatException($"Unknown escape \\{escaped}.")
                });
            }
            _position++;
            return builder.ToString();
        }

        private string Required() => String() ?? throw new FormatException("Expected a string, found null.");

        private int Int() => int.Parse(Word(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        private long Long() => long.Parse(Word(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        private bool Bool() => Word() switch
        {
            "1" => true,
            "0" => false,
            var other => throw new FormatException($"Expected 1 or 0, found '{other}'.")
        };

        private T Enum<T>() where T : struct, System.Enum => System.Enum.Parse<T>(Word());

        private int? NullableInt()
        {
            string word = Word();
            return word == Null ? null : int.Parse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        private int Count(string tag)
        {
            Tag(tag);
            return Int();
        }

        private List<T> Items<T>(int count, Func<T> item)
        {
            List<T> items = new(count);
            for (int index = 0; index < count; index++)
                items.Add(item());
            return items;
        }

        private List<string> StringList() => Items(Int(), Required);

        private List<string?> NullableStringList() => Items(Int(), String);

        private List<int> IntList() => Items(Int(), Int);

        public BytecodeModule Module()
        {
            Tag("module");
            List<SourceText> sources = Items(Count("sources"), () =>
            {
                Tag("source");
                string path = Required();
                string content = Required();
                return SourceText.From(content, path);
            });
            List<FletValue> constants = Items(Count("constants"), () =>
            {
                Tag("const");
                return Value();
            });
            List<Instruction> instructions = Items(Count("instructions"), () =>
            {
                Tag("i");
                OpCode opCode = Enum<OpCode>();
                int operand = Int();
                int operand2 = Int();
                int start = Int();
                int length = Int();
                return new Instruction(opCode, operand, operand2, new TextSpan(start, length), Int());
            });
            List<string> globals = Items(Count("globals"), () =>
            {
                Tag("global");
                return Required();
            });
            List<FletExportedGlobal> exported = Items(Count("exported"), () =>
            {
                Tag("export");
                return new FletExportedGlobal(Required(), Int(), String());
            });
            List<FletFunction> functions = Items(Count("functions"), Function);
            List<FletClass> classes = Items(Count("classes"), Class);
            List<FletEnumDefinition> enums = Items(Count("enums"), () =>
            {
                Tag("enum");
                int id = Int();
                string name = Required();
                List<FletEnumVariantDefinition> variants = Items(Int(), () =>
                {
                    Tag("variant");
                    string variantName = Required();
                    List<string> payload = StringList();
                    string marker = Peek();
                    List<string>? runtime = marker == Null ? NullMarker<List<string>>() : StringList();
                    return new FletEnumVariantDefinition(variantName, payload) { RuntimePayloadTypes = runtime };
                });
                return new FletEnumDefinition(id, name, variants);
            });
            List<FletRecordDefinition> records = Items(Count("records"), () =>
            {
                Tag("record");
                int id = Int();
                string name = Required();
                string key = Required();
                List<FletRecordFieldDefinition> fields = Items(Int(), () =>
                {
                    Tag("rfield");
                    return new FletRecordFieldDefinition(Required(), Required()) { RuntimeTypeName = String() };
                });
                return new FletRecordDefinition(id, name, key, fields);
            });
            List<FletEventHandler> handlers = Items(Count("handlers"), () =>
            {
                Tag("handler");
                string eventName = Required();
                int functionId = Int();
                int parameterCount = Int();
                int start = Int();
                int length = Int();
                return new FletEventHandler(eventName, functionId, parameterCount, new TextSpan(start, length), Int());
            });
            List<FletExternFunction> externs = Items(Count("externs"), () =>
            {
                Tag("extern");
                string name = Required();
                string library = Required();
                string symbol = Required();
                int sourceIndex = Int();
                int start = Int();
                int length = Int();
                string? free = String();
                string? language = String();
                string? owner = String();
                string? method = String();
                List<string> parameterNames = StringList();
                Tag("ereturn");
                FletExternType returnType = ExternType();
                List<FletExternType> parameters = Items(Count("eparams"), () =>
                {
                    Tag("eparam");
                    return ExternType();
                });
                return new FletExternFunction(
                    name, library, symbol, parameters, returnType, sourceIndex, new TextSpan(start, length), free)
                {
                    ForeignLanguage = language,
                    ForeignOwner = owner,
                    ForeignMethod = method,
                    ParameterNames = parameterNames
                };
            });
            FletDebugInfo debug = Debug();
            return new BytecodeModule(
                [.. sources], [.. constants], [.. instructions], [.. globals], [.. exported], [.. functions], [.. classes],
                [.. enums], [.. records], [.. handlers], [.. externs], debug);
        }

        private string Peek()
        {
            int saved = _position;
            while (_position < text.Length && (text[_position] == ' ' || text[_position] == '\n'))
                _position++;
            string word = _position < text.Length && text[_position] == '"' ? "\"" : Word();
            _position = saved;
            return word;
        }

        private T? NullMarker<T>() where T : class
        {
            Tag(Null);
            return null;
        }

        private FletParameterInfo Parameter()
        {
            Tag("param");
            return new FletParameterInfo(Required(), String(), Bool()) { RuntimeTypeName = String() };
        }

        private FletFunction Function()
        {
            Tag("function");
            string name = Required();
            int entry = Int();
            int localCount = Int();
            string? returnType = String();
            string? runtimeReturnType = String();
            List<FletParameterInfo> parameters = Items(Int(), Parameter);
            Tag("captured");
            List<int> captured = IntList();
            List<FletCapture> captures = Items(Count("captures"), () =>
            {
                Tag("capture");
                return new FletCapture(Enum<FletCaptureSource>(), Int());
            });
            Tag("celltypes");
            Dictionary<int, string>? cellTypes = null;
            int? cellCount = NullableInt();
            if (cellCount is int cells)
            {
                cellTypes = [];
                for (int index = 0; index < cells; index++)
                {
                    Tag("celltype");
                    int slot = Int();
                    cellTypes[slot] = Required();
                }
            }
            Tag("capturetypes");
            List<string?>? captureTypes = null;
            int? captureCount = NullableInt();
            if (captureCount is int count)
            {
                captureTypes = Items(count, () =>
                {
                    Tag("capturetype");
                    return String();
                });
            }
            return new FletFunction(name, entry, parameters, localCount, returnType)
            {
                RuntimeReturnTypeName = runtimeReturnType,
                CapturedLocals = captured,
                Captures = captures,
                CellTypeNames = cellTypes,
                CaptureTypeNames = captureTypes
            };
        }

        private FletClass Class()
        {
            Tag("class");
            int id = Int();
            string name = Required();
            bool isAbstract = Bool();
            bool isInterface = Bool();
            bool isStruct = Bool();
            int? baseId = NullableInt();
            bool isExported = Bool();
            Tag("interfaces");
            List<string> interfaces = StringList();
            Tag("compatible");
            List<int> compatible = IntList();
            Tag("assignable");
            List<string> assignable = StringList();
            List<FletField> fields = Items(Count("fields"), () =>
            {
                Tag("field");
                string fieldName = Required();
                string? typeName = String();
                bool isConst = Bool();
                bool isReadOnly = Bool();
                bool isPrivate = Bool();
                FletFieldDefaultKind kind = Enum<FletFieldDefaultKind>();
                string? runtimeType = String();
                return new FletField(fieldName, typeName, isConst, isReadOnly, isPrivate, Value(), kind)
                {
                    RuntimeTypeName = runtimeType
                };
            });
            List<FletStaticField> staticFields = Items(Count("staticfields"), () =>
            {
                Tag("sfield");
                return new FletStaticField(Required(), String(), Bool(), Bool(), Bool(), Int()) { RuntimeTypeName = String() };
            });
            Tag("ctor");
            FletConstructor? constructor = Peek() == Null ? NullMarker<FletConstructor>() : Constructor();
            List<FletConstructor> constructors = Items(Count("ctors"), () =>
            {
                Tag("constructor");
                return Constructor();
            });
            List<FletMethod> methods = Items(Count("methods"), () => Method("method"));
            List<FletMethod> staticMethods = Items(Count("staticmethods"), () => Method("smethod"));
            return new FletClass(
                id, name, isAbstract, isInterface, isStruct, baseId, interfaces, compatible, assignable, fields, staticFields,
                constructor, methods, staticMethods, isExported)
            {
                Constructors = constructors
            };
        }

        /// <summary>A constructor after its tag.</summary>
        private FletConstructor Constructor()
        {
            int functionId = Int();
            string? name = String();
            List<FletParameterInfo> parameters = Items(Int(), Parameter);
            return new FletConstructor(functionId, parameters) { Name = name };
        }

        private FletMethod Method(string tag)
        {
            Tag(tag);
            string name = Required();
            int functionId = Int();
            int parameterCount = Int();
            string? returnType = String();
            bool isAbstract = Bool();
            string? runtimeReturnType = String();
            string sourceName = Required();
            return new FletMethod(name, functionId, parameterCount, returnType, isAbstract)
            {
                RuntimeReturnTypeName = runtimeReturnType,
                SourceName = sourceName
            };
        }

        private FletExternType ExternType()
        {
            FletExternScalar scalar = Enum<FletExternScalar>();
            bool isList = Bool();
            bool isNullable = Bool();
            bool isReference = Bool();
            int recordId = Int();
            string? recordName = String();
            List<FletExternScalar> fields = Items(Int(), Enum<FletExternScalar>);
            FletExternType type = recordId >= 0
                ? FletExternType.Record(recordId, recordName!, fields)
                : new FletExternType(scalar, isList);
            return type with { IsNullable = isNullable, IsReference = isReference };
        }

        private FletValue Value()
        {
            string kind = Word();
            switch (kind)
            {
                case "null":
                    return FletValue.Null;
                case "bool":
                    return FletValue.FromBoolean(Bool());
                case "int":
                    return FletValue.FromInteger(Long());
                case "float":
                    return FletValue.FromFloat(double.Parse(Word(), NumberStyles.Float, CultureInfo.InvariantCulture));
                case "string":
                    return FletValue.FromString(Required());
                case "length":
                    double value = double.Parse(Word(), NumberStyles.Float, CultureInfo.InvariantCulture);
                    return FletValue.FromLength(new Length(value, Enum<LengthUnit>()));
                case "plist":
                    if (Int() != 0)
                        throw new FormatException("Only the empty persistent List is a constant.");
                    return FletValue.FromPersistentList(FletPersistentList.Empty);
                case "pmap":
                    if (Int() != 0)
                        throw new FormatException("Only the empty persistent Map is a constant.");
                    return FletValue.FromPersistentMap(FletPersistentMap.Empty);
                default:
                    throw new FormatException($"Unknown constant kind '{kind}'.");
            }
        }

        private FletDebugInfo Debug()
        {
            Tag("debug");
            List<FletSequencePoint> sequence = Items(Count("sequence"), () =>
            {
                Tag("seq");
                return new FletSequencePoint(Int(), Int(), Int(), Int());
            });
            List<FletValuePoint> valuePoints = Items(Count("valuepoints"), () =>
            {
                Tag("vp");
                int instruction = Int();
                int sourceIndex = Int();
                int line = Int();
                string? name = String();
                FletValuePointKind kind = Enum<FletValuePointKind>();
                return new FletValuePoint(instruction, sourceIndex, line, name, kind, Int());
            });
            List<FletLocalVariableInfo> moduleLocals = Locals("modulelocals");
            List<IReadOnlyList<FletLocalVariableInfo>> functionLocals =
                Items<IReadOnlyList<FletLocalVariableInfo>>(Count("functionlocals"), () => Locals("locals"));
            List<IReadOnlyList<string?>> upvalueNames = Items<IReadOnlyList<string?>>(Count("upvaluenames"), () =>
            {
                Tag("upvalues");
                return NullableStringList();
            });
            Tag("globaltypes");
            List<string?> globalTypes = NullableStringList();
            Tag("globaldeclarations");
            List<int> globalDeclarations = IntList();
            int instructionCount = Count("instructioncount");
            return new FletDebugInfo(
                [.. sequence], moduleLocals, [.. functionLocals], [.. upvalueNames], instructionCount, [.. globalTypes],
                [.. globalDeclarations], [.. valuePoints]);
        }

        private List<FletLocalVariableInfo> Locals(string tag) => Items(Count(tag), () =>
        {
            Tag("local");
            return new FletLocalVariableInfo(Required(), Int(), Bool(), String(), Bool(), Int(), Int());
        });
    }
}
