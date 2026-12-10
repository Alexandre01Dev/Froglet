using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private void PredeclareRecord(RecordDeclarationSyntax declaration, bool isExported)
    {
        string name = declaration.Identifier.Text;
        if (name == FletTypeFacts.Result)
        {
            Report("FLET1257", "Result is a built-in type and cannot be declared by user code.",
                declaration.Identifier.Span);
            return;
        }
        if (IsDeclaredUserTypeName(_currentModule, name))
        {
            Report("FLET1270", $"Type '{name}' is already declared.", declaration.Identifier.Span);
            return;
        }
        RecordBuilder builder = new(_recordBuilders.Count, name, declaration, _currentModule, isExported)
        {
            // Validated once every type is declared (ValidateRecordDeclaration); the names are needed earlier,
            // when another declaration's signature mentions this record.
            TypeParameters = declaration.TypeParameters?.Names.Where(parameter => parameter.Length > 0)
                .Distinct(StringComparer.Ordinal).ToArray() ?? [],
            SignatureName = CreateRecordSignatureName(name, _currentModule)
        };
        _currentModule.Records.Add(name, builder);
        _currentModule.LocalRecords.Add(name, builder);
        _recordsBySignatureName.Add(builder.SignatureName, builder);
        _recordBuilders.Add(builder);
    }

    private void ValidateRecordDeclaration(RecordDeclarationSyntax declaration)
    {
        if (!_currentModule.Records.TryGetValue(declaration.Identifier.Text, out RecordBuilder? builder) ||
            builder is null || !ReferenceEquals(builder.Module, _currentModule) ||
            !ReferenceEquals(builder.Declaration, declaration))
            return;

        builder.TypeParameters = ValidateTypeParameterList(declaration.TypeParameters, $"record '{builder.Name}'");
        EnterTypeParameterScope(builder.TypeParameters);
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (RecordFieldSyntax field in declaration.Fields)
        {
            ValidateTypeReference(field.Type);
            if (!names.Add(field.Identifier.Text))
            {
                Report("FLET1270", $"Record '{builder.Name}' declares field '{field.Identifier.Text}' more than once.",
                    field.Identifier.Span);
                continue;
            }
            builder.Fields.Add(new RecordFieldBuilder(field.Identifier.Text,
                ResolveVisibleTypeName(_currentModule, field.Type.Name), field.Span));
        }
        LeaveTypeParameterScope();
    }

    private bool TryResolveRecord(string name, out RecordBuilder? builder) =>
        _currentModule.Records.TryGetValue(
            !FletTypeFacts.IsNullableType(name) && name.EndsWith('>') ? GenericTypeNames.GetBaseName(name) : name,
            out builder);

    private bool TryResolveReceiverRecord(ExpressionSyntax receiver, out RecordBuilder? builder)
    {
        string receiverType = FletTypeFacts.GetNonNullableTypeName(StripRead(InferExpressionType(receiver)));
        return TryResolveRecord(receiverType, out builder);
    }

    private void EmitRecordInstruction(OpCode opCode, int operand, int operand2, TextSpan span) =>
        _instructions.Add(new Instruction(opCode, operand, operand2, span, _currentModule.Source.SourceIndex));

    /// <summary>
    /// The name the current module gives a record: an unqualified import first, then an alias form, and the
    /// record's signature name when the module has no name of its own for it.
    /// </summary>
    private string GetVisibleRecordTypeName(RecordBuilder builder) => _currentModule.Records
        .Where(pair => ReferenceEquals(pair.Value, builder))
        .Select(pair => pair.Key)
        .OrderBy(name => name.Contains('.') ? 1 : 0)
        .ThenBy(name => name, StringComparer.Ordinal)
        .FirstOrDefault() ?? builder.SignatureName;

    /// <summary>
    /// Names a record for modules that never imported it, as <c>Box.in.lib3</c>. A value reaches such a module
    /// through a signature (a callback parameter, an enum payload, a return type, an event contract), and its type
    /// must still resolve there to this declaration: without a name of its own, the declared name would mean
    /// nothing in that module, or a different type it declares, and the record's runtime identity would be lost.
    /// </summary>
    /// <remarks>
    /// <c>in</c> is a keyword, so no source can write the name as a type path, and no module name can shadow it;
    /// every type-name helper still reads it as one dotted name. The module part is the file name, made an
    /// identifier, with a numeric suffix in the rare case two modules share it.
    /// </remarks>
    private string CreateRecordSignatureName(string recordName, ModuleState module)
    {
        string fileName = Path.GetFileNameWithoutExtension(module.Source.SyntaxTree.Text.FilePath);
        StringBuilder moduleName = new(fileName.Length + 1);
        foreach (char character in fileName)
            moduleName.Append(char.IsLetterOrDigit(character) || character == '_' ? character : '_');
        if (moduleName.Length == 0 || !char.IsLetter(moduleName[0]) && moduleName[0] != '_')
            moduleName.Insert(0, '_');

        string prefix = $"{recordName}{RecordSignatureNameSeparator}{moduleName}";
        string signatureName = prefix;
        for (int suffix = 2; _recordsBySignatureName.ContainsKey(signatureName); suffix++)
            signatureName = $"{prefix}_{suffix}";
        return signatureName;
    }

    private const string RecordSignatureNameSeparator = ".in.";

    private static bool TryGetRecordField(RecordBuilder builder, string fieldName, out int index)
    {
        index = builder.Fields.FindIndex(field => field.Name == fieldName);
        return index >= 0;
    }

    private void CompileRecordConstruction(CallExpressionSyntax call, RecordBuilder builder,
        string? expectedType = null, IReadOnlyDictionary<string, string>? explicitTypeArguments = null)
    {
        IReadOnlyDictionary<string, string> typeArguments =
            explicitTypeArguments ?? GetRecordTypeArguments(call, builder, expectedType);
        VariableSymbol[] fieldValues = new VariableSymbol[builder.Fields.Count];
        bool[] assigned = new bool[builder.Fields.Count];
        for (int index = 0; index < builder.Fields.Count; index++)
        {
            fieldValues[index] = AllocateTemporary("record-field",
                SubstituteParameterType(builder.Fields[index].TypeName, typeArguments));
        }

        foreach (ExpressionSyntax argument in call.Arguments)
        {
            if (argument is not NamedArgumentSyntax named)
            {
                Report("FLET1276", $"Record '{builder.Name}' construction requires named values for every field.",
                    argument.Span);
                CompileExpression(argument);
                Emit(OpCode.Pop, argument.Span);
                continue;
            }
            if (!TryGetRecordField(builder, named.Name, out int fieldIndex))
            {
                Report("FLET1271", $"Record '{builder.Name}' has no field '{named.Name}'.", named.NameToken.Span);
                CompileExpression(named.Expression);
                Emit(OpCode.Pop, named.Expression.Span);
                continue;
            }
            if (assigned[fieldIndex])
            {
                Report("FLET1272", $"Record field '{named.Name}' is supplied more than once.", named.NameToken.Span);
                CompileExpression(named.Expression);
                Emit(OpCode.Pop, named.Expression.Span);
                continue;
            }

            assigned[fieldIndex] = true;
            string fieldType = SubstituteParameterType(
                ResolveVisibleTypeName(builder.Module, builder.Fields[fieldIndex].TypeName), typeArguments);
            CompileExpression(named.Expression, fieldType);
            ValidateRecordFieldType(InferExpressionType(named.Expression), fieldType, named.Name,
                named.Expression.Span);
            EmitTypeCheck(fieldType, named.Expression.Span);
            EmitCopyIfStruct(fieldType, named.Expression.Span);
            EmitStore(fieldValues[fieldIndex], named.Expression.Span);
        }

        for (int index = 0; index < builder.Fields.Count; index++)
        {
            if (assigned[index])
                continue;
            Report("FLET1276", $"Record '{builder.Name}' is missing required field '{builder.Fields[index].Name}'.",
                call.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), call.Span);
            EmitStore(fieldValues[index], call.Span);
        }

        foreach (VariableSymbol fieldValue in fieldValues)
            EmitLoad(fieldValue, call.Span);
        EmitRecordInstruction(OpCode.MakeRecord, builder.Id, fieldValues.Length, call.Span);
    }

    private void CompileRecordWith(RecordWithExpressionSyntax withExpression)
    {
        string receiverType = InferExpressionType(withExpression.Receiver);
        if (FletTypeFacts.IsNullableType(receiverType))
        {
            Report("FLET1273", "A copy-with update requires a non-nullable record value.",
                withExpression.Receiver.Span);
        }
        if (!TryResolveReceiverRecord(withExpression.Receiver, out RecordBuilder? builder) || builder is null)
        {
            Report("FLET1273", "The 'with' update target must be an immutable record value.",
                withExpression.Receiver.Span);
            CompileExpression(withExpression.Receiver);
            Emit(OpCode.Pop, withExpression.Receiver.Span);
            foreach (NamedArgumentSyntax update in withExpression.Updates)
            {
                CompileExpression(update.Expression);
                Emit(OpCode.Pop, update.Expression.Span);
            }
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), withExpression.Span);
            return;
        }

        VariableSymbol current = AllocateTemporary("record-with", builder.TypeParameters.Count == 0
            ? builder.Name
            : FletTypeFacts.GetNonNullableTypeName(receiverType));
        CompileExpression(withExpression.Receiver);
        EmitStore(current, withExpression.Receiver.Span);
        if (withExpression.Updates.Count == 0)
        {
            EmitLoad(current, withExpression.Span);
            Emit(OpCode.CopyRecord, builder.Id, withExpression.Span);
            return;
        }
        HashSet<string> updated = new(StringComparer.Ordinal);
        foreach (NamedArgumentSyntax update in withExpression.Updates)
        {
            if (!TryGetRecordField(builder, update.Name, out int fieldIndex))
            {
                Report("FLET1271", $"Record '{builder.Name}' has no field '{update.Name}'.", update.NameToken.Span);
                CompileExpression(update.Expression);
                Emit(OpCode.Pop, update.Expression.Span);
                continue;
            }
            if (!updated.Add(update.Name))
            {
                Report("FLET1272", $"Record field '{update.Name}' is updated more than once.", update.NameToken.Span);
                CompileExpression(update.Expression);
                Emit(OpCode.Pop, update.Expression.Span);
                continue;
            }

            string fieldType = GetRecordFieldType(builder, fieldIndex, receiverType);
            EmitLoad(current, update.Span);
            CompileExpression(update.Expression, fieldType);
            ValidateRecordFieldType(InferExpressionType(update.Expression), fieldType, update.Name,
                update.Expression.Span);
            EmitTypeCheck(fieldType, update.Expression.Span);
            EmitCopyIfStruct(fieldType, update.Expression.Span);
            EmitRecordInstruction(OpCode.UpdateRecordField, fieldIndex, builder.Id, update.Span);
            EmitStore(current, update.Span);
        }
        EmitLoad(current, withExpression.Span);
    }

    private void ValidateRecordFieldType(string sourceType, string targetType, string fieldName, TextSpan span)
    {
        if (IsTypeAssignableTo(sourceType, targetType))
            return;
        Report("FLET1275", $"Record field '{fieldName}' expects '{targetType}', but received '{sourceType}'.", span);
    }

    private sealed class RecordBuilder(
        int id, string name, RecordDeclarationSyntax declaration, ModuleState module, bool isExported)
    {
        public int Id { get; } = id;
        public string Name { get; } = name;
        public RecordDeclarationSyntax Declaration { get; } = declaration;
        public ModuleState Module { get; } = module;
        public bool IsExported { get; } = isExported;
        public IReadOnlyList<string> TypeParameters { get; set; } = [];
        /// <summary>The name every module resolves this record by; see <see cref="CreateRecordSignatureName"/>.</summary>
        public required string SignatureName { get; init; }
        public List<RecordFieldBuilder> Fields { get; } = [];
        public string RuntimeTypeKey =>
            FletRecordDefinition.CreateRuntimeTypeKey(Module.Source.SourceIndex, Id);

        public FletRecordDefinition ToDefinition(Func<ModuleState, string, string> normalizeTypeName) =>
            new(Id, Name, RuntimeTypeKey, Fields.Select(field =>
                new FletRecordFieldDefinition(field.Name, field.TypeName)
                {
                    RuntimeTypeName = BytecodeCompiler.NormalizeRuntimeTypeName(
                        Module, field.TypeName, normalizeTypeName)
                }).ToArray());
    }

    private sealed record RecordFieldBuilder(string Name, string TypeName, TextSpan Span);

    /// <summary>
    /// The record names one module resolves: its own records and its imports under the names it gave them, then
    /// every record of the program under its signature name.
    /// </summary>
    /// <remarks>
    /// Enumerating the scope yields the module's own names only: those are the names it can write and show.
    /// </remarks>
    private sealed class RecordScope(IReadOnlyDictionary<string, RecordBuilder> recordsBySignatureName)
        : IEnumerable<KeyValuePair<string, RecordBuilder>>
    {
        private readonly Dictionary<string, RecordBuilder> _named = new(StringComparer.Ordinal);

        public void Add(string name, RecordBuilder builder) => _named.Add(name, builder);

        public bool ContainsKey(string name) => TryGetValue(name, out _);

        public bool TryGetValue(string name, [MaybeNullWhen(false)] out RecordBuilder builder) =>
            _named.TryGetValue(name, out builder) || recordsBySignatureName.TryGetValue(name, out builder);

        public IEnumerator<KeyValuePair<string, RecordBuilder>> GetEnumerator() => _named.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
