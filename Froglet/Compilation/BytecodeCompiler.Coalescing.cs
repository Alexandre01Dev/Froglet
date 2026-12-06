using Froglet.Bytecode;
using Froglet.Compilation.Semantics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed partial class BytecodeCompiler
{
    private bool RejectUnsupportedCoalescingAssignment(
        ExpressionSyntax target, SyntaxToken operatorToken, ExpressionSyntax expression, bool valueRequired)
    {
        if (operatorToken.Kind != SyntaxKind.QuestionQuestionEqualsToken)
            return false;

        Report("FLET1236", "The '??=' operator supports optional variables, fields, and indexed targets only.",
            operatorToken.Span);
        CompileExpression(target);
        Emit(OpCode.Pop, target.Span);
        CompileExpression(expression);
        if (!valueRequired)
            Emit(OpCode.Pop, expression.Span);
        return true;
    }

    private void ValidateCoalescingOperands(BinaryExpressionSyntax binary, string leftType, string rightType)
    {
        if (leftType is FletTypeFacts.Null or FletTypeFacts.Any)
        {
            return;
        }
        if (!FletTypeFacts.IsNullableType(leftType))
        {
            Report("FLET1236", $"The left side of '??' must be optional, but found '{leftType}'.", binary.Left.Span);
            return;
        }

        string expectedType = CanCoalescingFallbackBeNull(rightType)
            ? leftType
            : FletTypeFacts.GetNonNullableTypeName(leftType);
        if (!IsTypeAssignableTo(rightType, expectedType))
        {
            Report("FLET1215", $"The fallback of '??' must be assignable to '{expectedType}', but found '{rightType}'.",
                binary.Right.Span);
        }
    }

    private string InferCoalescingType(BinaryExpressionSyntax binary)
    {
        string leftType = InferCoalescingLeftType(binary.Left);
        return InferCoalescedResultType(leftType, InferExpressionType(binary.Right));
    }

    private string InferCoalescedResultType(string leftType, string rightType)
    {
        if (leftType == FletTypeFacts.Null)
            return rightType;
        if (!FletTypeFacts.IsNullableType(leftType))
            return leftType;
        if (rightType == FletTypeFacts.Any)
            return FletTypeFacts.Any;
        string valueType = FletTypeFacts.GetNonNullableTypeName(leftType);
        return CanCoalescingFallbackBeNull(rightType) ? $"{valueType}?" : valueType;
    }

    private string InferMemberAssignmentType(MemberAssignmentExpressionSyntax assignment)
    {
        if (assignment.OperatorToken.Kind != SyntaxKind.QuestionQuestionEqualsToken)
            return InferExpressionType(assignment.Expression);

        string targetType = InferMemberAccessType(assignment.Target);
        string fallbackType = InferExpressionType(assignment.Expression);
        string optionalLeft = TypeAnalysisFacts.MakeSafeResultType(targetType, isSafe: true);
        string coalesced = InferCoalescedResultType(optionalLeft, fallbackType);
        return TypeAnalysisFacts.MakeSafeResultType(coalesced, assignment.Target.IsSafe);
    }

    private string InferIndexAssignmentType(IndexAssignmentExpressionSyntax assignment)
    {
        if (assignment.OperatorToken.Kind != SyntaxKind.QuestionQuestionEqualsToken)
            return InferExpressionType(assignment.Expression);

        string rawReceiverType = InferExpressionType(assignment.Target.Receiver);
        if (rawReceiverType == FletTypeFacts.Null)
            return FletTypeFacts.Null;

        string receiverType = FletTypeFacts.GetNonNullableTypeName(rawReceiverType);
        string elementType = InferIndexElementOrValueType(receiverType);
        string optionalLeft = TypeAnalysisFacts.MakeSafeResultType(elementType, isSafe: true);
        string coalesced = InferCoalescedResultType(optionalLeft, InferExpressionType(assignment.Expression));
        return TypeAnalysisFacts.MakeSafeResultType(coalesced, assignment.Target.IsSafe);
    }

    private string InferIndexElementOrValueType(string receiverType)
    {
        if (FletTypeFacts.TryGetListElementType(receiverType, out string elementType))
            return elementType;
        if (TryInferCollectionIndexType(receiverType, out string collectionElementType))
            return collectionElementType;
        return FletTypeFacts.TryGetMapTypes(receiverType, out _, out string valueType)
            ? valueType
            : FletTypeFacts.Any;
    }

    /// <summary>
    /// The non-optional type a <c>left ?? right</c> with an optional left is known to produce, when the code should
    /// say so with a check on each path: the inferred type is the left's value type (the fallback cannot be null
    /// and is not dynamic) and that type is a number, a Bool or a String — the values the typed tiers hold
    /// unboxed, and whose check on an already-matching value cannot fail. Null otherwise.
    /// </summary>
    private static string? CoalescedValueType(string leftType, string inferred)
    {
        string valueType = FletTypeFacts.GetNonNullableTypeName(leftType);
        if (inferred != valueType || FletTypeFacts.IsNullableType(inferred))
            return null;
        return FletTypeFacts.IsNumericType(valueType) || valueType is FletTypeFacts.Bool or FletTypeFacts.String
            ? valueType
            : null;
    }

    /// <summary>
    /// A payload's static type when the typed tiers hold it unboxed and a check of it is worth emitting: a concrete
    /// number, a Bool or a String. Null for anything else, a nullable or a type parameter included.
    /// </summary>
    private static string? UnboxedPayloadType(string type) =>
        type is FletTypeFacts.Bool or FletTypeFacts.String ||
        (type != FletTypeFacts.Number && FletTypeFacts.TryGetNumericType(type, out _))
            ? type
            : null;

    private static bool CanCoalescingFallbackBeNull(string type) =>
        type == FletTypeFacts.Null || FletTypeFacts.IsNullableType(type);

    private void CompileSafeIndexExpression(IndexExpressionSyntax index)
    {
        ValidateIndexType(index.Receiver, index.Index, allowSafeReceiver: true);
        string rawReceiverType = InferExpressionType(index.Receiver);
        string receiverType = FletTypeFacts.GetNonNullableTypeName(rawReceiverType);
        string resultType = InferIndexExpressionType(index);
        if (rawReceiverType == FletTypeFacts.Null)
        {
            CompileExpression(index.Receiver);
            Emit(OpCode.Pop, index.Receiver.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), index.Span);
            if (resultType != FletTypeFacts.Any)
                EmitTypeCheck(resultType, index.Span);
            return;
        }

        VariableSymbol receiver = AllocateTemporary("safe-receiver", rawReceiverType);
        CompileExpression(index.Receiver);
        EmitStore(receiver, index.Receiver.Span);
        EmitLoad(receiver, index.Receiver.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), index.Receiver.Span);
        Emit(OpCode.Equal, index.Receiver.Span);
        int jumpToAccess = EmitJump(OpCode.JumpIfFalse, index.Span);

        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), index.Span);
        if (resultType != FletTypeFacts.Any)
            EmitTypeCheck(resultType, index.Span);
        int jumpToEnd = EmitJump(OpCode.Jump, index.Span);

        PatchJump(jumpToAccess, _instructions.Count);
        EmitLoad(receiver, index.Receiver.Span);
        if (FletTypeFacts.IsNullableType(rawReceiverType) && receiverType != FletTypeFacts.Any)
            EmitTypeCheck(receiverType, index.Receiver.Span);
        CompileExpression(index.Index);
        Emit(OpCode.GetIndex, index.Span);
        if (resultType != FletTypeFacts.Any)
            EmitTypeCheck(resultType, index.Span);

        PatchJump(jumpToEnd, _instructions.Count);
    }

    private void CompileMemberCoalescingAssignment(MemberAssignmentExpressionSyntax assignment, bool valueRequired)
    {
        MemberAccessExpressionSyntax target = assignment.Target;
        if (ReportConstantMemberMisuse(target, "assigned"))
        {
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }

        if (!target.IsSafe)
        {
            CompileNonSafeMemberCoalescingAssignment(assignment, valueRequired, overallIsSafe: false);
            return;
        }

        string rawReceiverType = InferExpressionType(target.Receiver);
        string receiverType = FletTypeFacts.GetNonNullableTypeName(rawReceiverType);
        if (rawReceiverType == FletTypeFacts.Null)
        {
            CompileExpression(target.Receiver);
            Emit(OpCode.Pop, target.Receiver.Span);
            if (valueRequired)
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), assignment.Span);
            return;
        }

        string overallResultType = InferMemberAssignmentType(assignment);
        VariableSymbol receiver = AllocateTemporary("safe-receiver", rawReceiverType);
        CompileExpression(target.Receiver);
        EmitStore(receiver, target.Receiver.Span);
        EmitLoad(receiver, target.Receiver.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), target.Receiver.Span);
        Emit(OpCode.Equal, target.Receiver.Span);
        int jumpToAccess = EmitJump(OpCode.JumpIfFalse, assignment.Span);

        if (valueRequired)
        {
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), assignment.Span);
            if (overallResultType != FletTypeFacts.Any)
                EmitTypeCheck(overallResultType, assignment.Span);
        }
        int jumpToEnd = EmitJump(OpCode.Jump, assignment.Span);

        PatchJump(jumpToAccess, _instructions.Count);
        VariableSymbol nonNullReceiver = receiver;
        if (FletTypeFacts.IsNullableType(rawReceiverType) && receiverType != FletTypeFacts.Any)
        {
            nonNullReceiver = AllocateTemporary("safe-member-target", receiverType) with
            {
                TypeName = receiverType,
                InferredTypeName = receiverType
            };
            EmitLoad(receiver, target.Receiver.Span);
            EmitTypeCheck(receiverType, target.Receiver.Span);
            EmitStore(nonNullReceiver, target.Receiver.Span);
        }
        else
        {
            nonNullReceiver = receiver with { TypeName = receiverType, InferredTypeName = receiverType };
        }

        string temporaryName = $"$safe_member_receiver_{_temporaryCounter}";
        SyntaxToken identifier = new(SyntaxKind.IdentifierToken, target.Receiver.Span.Start, temporaryName);
        _scopes.Add(new Dictionary<string, VariableSymbol>(StringComparer.Ordinal)
        {
            [temporaryName] = nonNullReceiver
        });
        MemberAccessExpressionSyntax safeTarget = new(
            new NameExpressionSyntax(identifier),
            new SyntaxToken(SyntaxKind.DotToken, target.DotToken.Position, "."),
            target.NameToken);
        CompileNonSafeMemberCoalescingAssignment(
            new MemberAssignmentExpressionSyntax(safeTarget, assignment.OperatorToken, assignment.Expression),
            valueRequired,
            overallIsSafe: true);
        PopScope();

        PatchJump(jumpToEnd, _instructions.Count);
    }

    private void CompileNonSafeMemberCoalescingAssignment(
        MemberAssignmentExpressionSyntax assignment,
        bool valueRequired,
        bool overallIsSafe)
    {
        MemberAccessExpressionSyntax target = assignment.Target;
        ValidateNonNullableReceiver(target);
        if (TryRejectNewtypeMemberAssignment(target))
        {
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (TryResolveReceiverRecord(target.Receiver, out RecordBuilder? recordBuilder) && recordBuilder is not null)
        {
            if (!TryGetRecordField(recordBuilder, target.NameToken.Text, out _))
                Report("FLET1271", $"Record '{recordBuilder.Name}' has no field '{target.NameToken.Text}'.",
                    target.NameToken.Span);
            else
                Report("FLET1274", $"Record field '{target.NameToken.Text}' is immutable; " +
                    "use 'with' to copy-update it.", target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }

        if (TryResolveTypeReceiver(target.Receiver, out ClassBuilder? staticType) && staticType is not null)
        {
            if (!staticType.StaticFields.TryGetValue(target.NameToken.Text, out FieldBuilder? staticField))
            {
                Report("FLET1438", $"Type '{staticType.Name}' has no static field '{target.NameToken.Text}'.",
                    target.NameToken.Span);
                CompileExpression(assignment.Expression);
                if (!valueRequired)
                    Emit(OpCode.Pop, assignment.Span);
                return;
            }
            if (staticField.IsConst || staticField.IsReadOnly && !CanWriteField(staticField, staticType))
                Report("FLET1404", $"Cannot assign to static field '{staticType.Name}.{staticField.Name}'.",
                    target.NameToken.Span);

            string? staticTargetType = staticField.TypeName;
            ValidateOptionalCoalescingTargetType(staticTargetType, "field", staticField.Name, target.NameToken.Span);
            EmitCoalescedTargetAssignment(
                assignment,
                staticTargetType,
                "static field",
                staticField.Name,
                valueRequired,
                overallIsSafe,
                emitRead: () => Emit(OpCode.LoadGlobal, staticField.GlobalSlot, target.Span),
                emitWrite: () =>
                {
                    if (valueRequired)
                        Emit(OpCode.Duplicate, assignment.Span);
                    Emit(OpCode.StoreGlobal, staticField.GlobalSlot, assignment.Span);
                });
            return;
        }

        if (!TryResolveReceiverClass(target.Receiver, out ClassBuilder? classBuilder) || classBuilder is null)
        {
            string propertyType = InferMemberAccessType(target);
            if (TryGetFlatNative(target.Receiver, target.NameToken.Text, "=", 2, out NativeFunctionDescriptor? setter))
            {
                if (!TryGetFlatNative(target.Receiver, target.NameToken.Text, "", 1, out NativeFunctionDescriptor? getter))
                {
                    Report("FLET1231", $"Property '{target.NameToken.Text}' cannot be read, so it cannot be updated.",
                        target.Span);
                    CompileExpression(assignment.Expression);
                    if (!valueRequired)
                        Emit(OpCode.Pop, assignment.Span);
                    return;
                }
                ValidateOptionalCoalescingTargetType(propertyType, "property", target.NameToken.Text, target.NameToken.Span);
                VariableSymbol flatReceiver = AllocateTemporary("coalesce-receiver", InferExpressionType(target.Receiver));
                CompileExpression(target.Receiver);
                EmitStore(flatReceiver, target.Receiver.Span);
                EmitCoalescedTargetAssignment(
                    assignment,
                    propertyType,
                    "property",
                    target.NameToken.Text,
                    valueRequired,
                    overallIsSafe,
                    emitRead: () =>
                    {
                        EmitLoad(flatReceiver, target.Receiver.Span);
                        _instructions.Add(new Instruction(
                            OpCode.CallNative, getter!.Id, 1, target.Span, _currentModule.Source.SourceIndex));
                    },
                    emitWrite: null,
                    emitEvaluateAndWrite: compileValue =>
                    {
                        EmitLoad(flatReceiver, target.Receiver.Span);
                        compileValue();
                        _instructions.Add(new Instruction(
                            OpCode.CallNative, setter!.Id, 2, assignment.Span, _currentModule.Source.SourceIndex));
                        if (!valueRequired)
                            Emit(OpCode.Pop, assignment.Span);
                    });
                return;
            }

            string runtimeReceiverType = FletTypeFacts.GetRuntimeTypeName(InferExpressionType(target.Receiver));
            if (!_host.TryResolveMember(runtimeReceiverType, target.NameToken.Text, out NativeMemberDescriptor? member) ||
                member is null || member.Kind != NativeMemberKind.Property || !member.IsWritable)
            {
                Report("FLET1231", $"Property '{runtimeReceiverType}.{target.NameToken.Text}' is not writable.",
                    target.Span);
                CompileExpression(assignment.Expression);
                if (!valueRequired)
                    Emit(OpCode.Pop, assignment.Span);
                return;
            }
            ValidateOptionalCoalescingTargetType(propertyType, "property", target.NameToken.Text, target.NameToken.Span);
            VariableSymbol nativeReceiver = AllocateTemporary("coalesce-receiver", InferExpressionType(target.Receiver));
            CompileExpression(target.Receiver);
            EmitStore(nativeReceiver, target.Receiver.Span);
            int propertyName = AddConstant(FletValue.FromString(target.NameToken.Text));
            EmitCoalescedTargetAssignment(
                assignment,
                propertyType,
                "property",
                target.NameToken.Text,
                valueRequired,
                overallIsSafe,
                emitRead: () =>
                {
                    EmitLoad(nativeReceiver, target.Receiver.Span);
                    Emit(OpCode.GetNativeProperty, propertyName, target.Span);
                },
                emitWrite: null,
                emitEvaluateAndWrite: compileValue =>
                {
                    EmitLoad(nativeReceiver, target.Receiver.Span);
                    Emit(OpCode.CreateNativePropertyReference, propertyName, target.Span);
                    compileValue();
                    Emit(
                        valueRequired ? OpCode.StoreReference : OpCode.StoreReferenceDiscard,
                        assignment.Span);
                });
            return;
        }

        if (!classBuilder.Fields.TryGetValue(target.NameToken.Text, out FieldBuilder? field))
        {
            Report(
                "FLET1403",
                $"Class '{classBuilder.Name}' has no field '{target.NameToken.Text}'.",
                target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (!CanAccessField(field, classBuilder))
        {
            Report(
                "FLET1411",
                $"Field '{field.Name}' is private to class '{classBuilder.Name}'.",
                target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (field.IsConst)
        {
            Report("FLET1404", $"Cannot assign to constant field '{field.Name}'.", target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }
        if (field.IsReadOnly && !CanWriteField(field, classBuilder))
        {
            Report(
                "FLET1412",
                $"Readonly field '{field.Name}' can be written only inside class '{classBuilder.Name}'.",
                target.NameToken.Span);
            CompileExpression(assignment.Expression);
            if (!valueRequired)
                Emit(OpCode.Pop, assignment.Span);
            return;
        }

        string fieldType = ResolveVisibleTypeName(field.DeclaringType.Module, field.StaticTypeName);
        ValidateOptionalCoalescingTargetType(fieldType, "field", field.Name, target.NameToken.Span);

        bool directStructAccess = classBuilder.IsStruct && target.Receiver is NameExpressionSyntax;
        VariableSymbol? cachedReceiver = null;
        if (!directStructAccess)
        {
            cachedReceiver = AllocateTemporary("coalesce-receiver", InferExpressionType(target.Receiver));
            CompileExpression(target.Receiver);
            EmitStore(cachedReceiver, target.Receiver.Span);
        }

        void EmitLoadReceiver()
        {
            if (directStructAccess)
                CompileExpression(target.Receiver);
            else
                EmitLoad(cachedReceiver!, target.Receiver.Span);
        }

        EmitCoalescedTargetAssignment(
            assignment,
            fieldType,
            "field",
            field.Name,
            valueRequired,
            overallIsSafe,
            emitRead: () =>
            {
                EmitLoadReceiver();
                _instructions.Add(new Instruction(
                    OpCode.GetObjectField,
                    field.Slot,
                    classBuilder.Id,
                    target.Span,
                    _currentModule.Source.SourceIndex));
            },
            emitWrite: null,
            emitEvaluateAndWrite: compileValue =>
            {
                EmitLoadReceiver();
                compileValue();
                _instructions.Add(new Instruction(
                    OpCode.SetObjectField,
                    field.Slot,
                    classBuilder.Id,
                    assignment.Span,
                    _currentModule.Source.SourceIndex));
                if (!valueRequired)
                    Emit(OpCode.Pop, assignment.Span);
            });
    }

    private void ValidateOptionalCoalescingTargetType(string? targetType, string kind, string name, TextSpan span)
    {
        if (targetType is not null &&
            targetType != FletTypeFacts.Any &&
            !FletTypeFacts.IsNullableType(targetType))
        {
            Report("FLET1236", $"The '??=' operator requires an optional {kind}, but '{name}' is '{targetType}'.", span);
        }
    }

    private void EmitCoalescedTargetAssignment(
        MemberAssignmentExpressionSyntax assignment,
        string? targetType,
        string targetKind,
        string targetName,
        bool valueRequired,
        bool overallIsSafe,
        Action emitRead,
        Action? emitWrite,
        Action<Action>? emitEvaluateAndWrite = null)
    {
        emitRead();
        Emit(OpCode.Duplicate, assignment.Target.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), assignment.Target.Span);
        Emit(OpCode.Equal, assignment.Target.Span);
        int keepExisting = EmitJump(OpCode.JumpIfFalse, assignment.Span);

        Emit(OpCode.Pop, assignment.Span);

        void CompileValidatedValue()
        {
            CompileExpression(assignment.Expression, targetType);
            string assignedType = InferExpressionType(assignment.Expression);
            ValidateTypeCompatibility(assignedType, targetType, targetKind, targetName, assignment.Expression.Span);
            if (targetType is not null &&
                (assignedType == FletTypeFacts.Any ||
                 TypeAnalysisFacts.RequiresNumericRuntimeTypeCheck(assignedType, targetType)))
            {
                EmitTypeCheck(targetType, assignment.Target.Span);
            }
            EmitCopyIfStruct(SelectCopyType(targetType, assignedType), assignment.Span);
        }

        if (emitEvaluateAndWrite is not null)
        {
            emitEvaluateAndWrite(CompileValidatedValue);
        }
        else
        {
            CompileValidatedValue();
            emitWrite!();
        }

        string? resultCheckType = valueRequired
            ? SelectCoalescingAssignmentCheckType(targetType, InferExpressionType(assignment.Expression), overallIsSafe)
            : null;
        if (resultCheckType is not null)
            EmitTypeCheck(resultCheckType, assignment.Span);

        int end = EmitJump(OpCode.Jump, assignment.Span);
        PatchJump(keepExisting, _instructions.Count);
        if (!valueRequired)
            Emit(OpCode.Pop, assignment.Span);
        else if (resultCheckType is not null)
            EmitTypeCheck(resultCheckType, assignment.Span);
        PatchJump(end, _instructions.Count);
    }

    private string? SelectCoalescingAssignmentCheckType(string? targetType, string fallbackType, bool overallIsSafe)
    {
        if (targetType is null or FletTypeFacts.Any)
            return null;

        string nullableLeft = TypeAnalysisFacts.MakeSafeResultType(targetType, isSafe: true);
        if (overallIsSafe)
            return nullableLeft == FletTypeFacts.Any ? null : nullableLeft;

        string inferred = InferCoalescedResultType(nullableLeft, fallbackType);
        return CoalescedValueType(nullableLeft, inferred) ?? (nullableLeft == FletTypeFacts.Any ? null : nullableLeft);
    }

    private void CompileIndexCoalescingAssignment(IndexAssignmentExpressionSyntax assignment, bool valueRequired)
    {
        IndexExpressionSyntax target = assignment.Target;
        ValidatePersistentIndexAssignment(assignment);
        ValidateReadOnlyIndexWrite(target.Receiver, target.Span);
        if (!target.IsSafe)
            ValidateNonNullableReceiver(target.Receiver, target.Receiver.Span);
        ValidateIndexType(target.Receiver, target.Index, allowSafeReceiver: target.IsSafe);

        string rawReceiverType = InferExpressionType(target.Receiver);
        string receiverType = FletTypeFacts.GetNonNullableTypeName(rawReceiverType);
        bool isMap = FletTypeFacts.IsMapType(receiverType);
        bool isSortedMap = FletTypeFacts.TryGetKeyedCollectionType(
            receiverType, out string keyedName, out _, out string sortedValueType) &&
            keyedName == FletTypeFacts.SortedMap;
        bool isDynamicReceiver = receiverType == FletTypeFacts.Any;
        bool isListLike = FletTypeFacts.TryGetListElementType(receiverType, out string listElementType);
        string targetType;
        if (FletTypeFacts.TryGetMapTypes(receiverType, out _, out string mapValueType))
        {
            targetType = mapValueType;
        }
        else if (isSortedMap)
        {
            targetType = sortedValueType;
        }
        else if (isListLike)
        {
            targetType = listElementType;
            if (targetType != FletTypeFacts.Any && !FletTypeFacts.IsNullableType(targetType))
            {
                Report(
                    "FLET1236",
                    $"The '??=' operator requires an optional element type, but found '{targetType}'.",
                    target.Span);
            }
        }
        else if (TryInferCollectionIndexType(receiverType, out string collectionElementType))
        {
            targetType = collectionElementType;
            if (targetType != FletTypeFacts.Any && !FletTypeFacts.IsNullableType(targetType))
            {
                Report(
                    "FLET1236",
                    $"The '??=' operator requires an optional element type, but found '{targetType}'.",
                    target.Span);
            }
        }
        else
        {
            targetType = FletTypeFacts.Any;
        }

        if (rawReceiverType == FletTypeFacts.Null)
        {
            CompileExpression(target.Receiver);
            Emit(OpCode.Pop, target.Receiver.Span);
            if (!target.IsSafe)
            {
                CompileExpression(target.Index);
                Emit(OpCode.Pop, target.Index.Span);
                CompileExpression(assignment.Expression);
                if (!valueRequired)
                    Emit(OpCode.Pop, assignment.Span);
                return;
            }
            if (valueRequired)
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), assignment.Span);
            return;
        }

        string? resultCheckType = valueRequired
            ? SelectCoalescingAssignmentCheckType(targetType, InferExpressionType(assignment.Expression), target.IsSafe)
            : null;

        VariableSymbol receiver = AllocateTemporary("coalesce-receiver", rawReceiverType);
        CompileExpression(target.Receiver);
        EmitStore(receiver, target.Receiver.Span);

        int? jumpPastSafe = null;
        if (target.IsSafe)
        {
            EmitLoad(receiver, target.Receiver.Span);
            Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), target.Receiver.Span);
            Emit(OpCode.Equal, target.Receiver.Span);
            int jumpToAccess = EmitJump(OpCode.JumpIfFalse, assignment.Span);

            if (valueRequired)
            {
                Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), assignment.Span);
                if (resultCheckType is not null)
                    EmitTypeCheck(resultCheckType, assignment.Span);
            }
            jumpPastSafe = EmitJump(OpCode.Jump, assignment.Span);
            PatchJump(jumpToAccess, _instructions.Count);
        }

        VariableSymbol nonNullReceiver = receiver;
        if (FletTypeFacts.IsNullableType(rawReceiverType) && receiverType != FletTypeFacts.Any)
        {
            nonNullReceiver = AllocateTemporary("coalesce-target", receiverType);
            EmitLoad(receiver, target.Receiver.Span);
            EmitTypeCheck(receiverType, target.Receiver.Span);
            EmitStore(nonNullReceiver, target.Receiver.Span);
        }

        VariableSymbol indexTemp = AllocateTemporary("coalesce-index", InferExpressionType(target.Index));
        CompileExpression(target.Index);
        EmitStore(indexTemp, target.Index.Span);

        EmitReadIndexForCoalescing(nonNullReceiver, indexTemp, target, isMap || isSortedMap, isDynamicReceiver);

        Emit(OpCode.Duplicate, assignment.Span);
        Emit(OpCode.LoadConstant, AddConstant(FletValue.Null), assignment.Span);
        Emit(OpCode.Equal, assignment.Span);
        int keepExisting = EmitJump(OpCode.JumpIfFalse, assignment.Span);

        Emit(OpCode.Pop, assignment.Span);
        EmitLoad(nonNullReceiver, target.Receiver.Span);
        EmitLoad(indexTemp, target.Index.Span);
        CompileExpression(assignment.Expression, targetType);
        string assignedType = InferExpressionType(assignment.Expression);
        if (isListLike && targetType != FletTypeFacts.Any && !IsTypeAssignableTo(assignedType, targetType))
        {
            Report("FLET1226", $"List element expects '{targetType}', but received '{assignedType}'.",
                assignment.Expression.Span);
        }
        else
        {
            ValidateTypeCompatibility(assignedType, targetType, "indexed value", "index", assignment.Expression.Span);
        }
        if (targetType != FletTypeFacts.Any &&
            (assignedType == FletTypeFacts.Any ||
             TypeAnalysisFacts.RequiresNumericRuntimeTypeCheck(assignedType, targetType)))
        {
            EmitTypeCheck(targetType, assignment.Expression.Span);
        }
        EmitCopyIfStruct(SelectCopyType(targetType, assignedType), assignment.Span);
        Emit(OpCode.SetIndex, assignment.Span);

        if (!valueRequired)
            Emit(OpCode.Pop, assignment.Span);
        else if (resultCheckType is not null)
            EmitTypeCheck(resultCheckType, assignment.Span);

        int end = EmitJump(OpCode.Jump, assignment.Span);
        PatchJump(keepExisting, _instructions.Count);
        if (!valueRequired)
            Emit(OpCode.Pop, assignment.Span);
        else if (resultCheckType is not null)
            EmitTypeCheck(resultCheckType, assignment.Span);

        PatchJump(end, _instructions.Count);
        if (jumpPastSafe is { } safeEnd)
            PatchJump(safeEnd, _instructions.Count);
    }

    private void EmitReadIndexForCoalescing(
        VariableSymbol receiver,
        VariableSymbol indexTemp,
        IndexExpressionSyntax target,
        bool useMapGet,
        bool isDynamicReceiver)
    {
        if (useMapGet)
        {
            EmitLoad(receiver, target.Receiver.Span);
            EmitLoad(indexTemp, target.Index.Span);
            EmitMapGetCall(target.Span);
            return;
        }

        if (!isDynamicReceiver)
        {
            EmitLoad(receiver, target.Receiver.Span);
            EmitLoad(indexTemp, target.Index.Span);
            Emit(OpCode.GetIndex, target.Span);
            return;
        }

        EmitLoad(receiver, target.Receiver.Span);
        Emit(OpCode.TypeIs, AddConstant(FletValue.FromString(FletTypeFacts.Map)), target.Span);
        int notMap = EmitJump(OpCode.JumpIfFalse, target.Span);
        EmitLoad(receiver, target.Receiver.Span);
        EmitLoad(indexTemp, target.Index.Span);
        EmitMapGetCall(target.Span);
        int doneMap = EmitJump(OpCode.Jump, target.Span);

        PatchJump(notMap, _instructions.Count);
        EmitLoad(receiver, target.Receiver.Span);
        Emit(OpCode.TypeIs, AddConstant(FletValue.FromString(FletTypeFacts.SortedMap)), target.Span);
        int notSortedMap = EmitJump(OpCode.JumpIfFalse, target.Span);
        EmitLoad(receiver, target.Receiver.Span);
        EmitLoad(indexTemp, target.Index.Span);
        EmitMapGetCall(target.Span);
        int doneSortedMap = EmitJump(OpCode.Jump, target.Span);

        PatchJump(notSortedMap, _instructions.Count);
        EmitLoad(receiver, target.Receiver.Span);
        EmitLoad(indexTemp, target.Index.Span);
        Emit(OpCode.GetIndex, target.Span);

        PatchJump(doneMap, _instructions.Count);
        PatchJump(doneSortedMap, _instructions.Count);
    }

    private void EmitMapGetCall(TextSpan span) =>
        _instructions.Add(new Instruction(
            OpCode.CallNativeMethod,
            AddConstant(FletValue.FromString("get")),
            1,
            span,
            _currentModule.Source.SourceIndex));
}
