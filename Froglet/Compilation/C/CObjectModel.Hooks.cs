using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;

namespace Froglet.Compilation.C;

/// <summary>
/// The `hashCode` and `toString` hooks in a class's table: a map of keys of any kind runs the first to hash an
/// instance as the virtual machine's GetObjectHashCode does (CFunctionEmitter.MapHooks.cs), and displaying an
/// instance runs the second as GetObjectDisplayString does (froglet-rt-text.h).
/// </summary>
internal sealed partial class CObjectModel
{
    /// <summary>
    /// The `hashCode` method a class's instances are hashed with, as the virtual machine finds it — by name, on
    /// the class or a base — when it is <c>fun hashCode(): Int</c> and emitted, or null.
    /// </summary>
    internal FletMethod? TryGetHashCodeHook(FletClass definition)
    {
        if (definition.FindMethod("hashCode") is not { FunctionId: >= 0, IsAbstract: false } method ||
            !_functions.TryGetValue(method.FunctionId, out TypedFunction? typed) ||
            typed.ParameterTypes.Length != 1 ||
            CValueModel.TryGetCType(_module, typed.ParameterTypes[0]) != "FrogletValue" ||
            CValueModel.TryGetCType(_module, typed.ReturnType) != "int64_t")
            return null;
        return method;
    }

    /// <summary>
    /// The `toString` method an instance is displayed through, found the same way, when it takes nothing but
    /// its receiver, returns a value the runtime holds as a dynamic value and is emitted, or null.
    /// </summary>
    internal FletMethod? TryGetToStringHook(FletClass definition)
    {
        if (definition.FindMethod("toString") is not { FunctionId: >= 0, IsAbstract: false } method ||
            !_functions.TryGetValue(method.FunctionId, out TypedFunction? typed) ||
            typed.ParameterTypes.Length != 1 ||
            CValueModel.TryGetCType(_module, typed.ParameterTypes[0]) != "FrogletValue" ||
            CValueModel.TryGetCType(_module, typed.ReturnType) != "FrogletValue")
            return null;
        return method;
    }

    /// <summary>
    /// Whether every instance the unit can make is displayed through a pure `toString` hook. Purity is what
    /// keeps a display exact: the virtual machine's display context is per thread and re-entrant, so a `str` or
    /// `print` a hook ran during a display would share the outer one's budget and cycle set — which the
    /// native runtime's own `str` and `print` do not do.
    /// </summary>
    internal bool EveryInstanceHasToString => _everyInstanceHasToString ??= _module.Classes
        .Where(definition => !definition.IsStruct && !definition.IsInterface && !definition.IsAbstract)
        .All(definition => TryGetToStringHook(definition) is { } method && IsPureHook(_module, method));

    private bool? _everyInstanceHasToString;

    /// <summary>
    /// Whether a hook is pure: its body reads locals and fields and computes, and calls nothing, displays
    /// nothing and stores nowhere but its own locals. An equality it runs can only run the unit's `equals`
    /// hooks, which callers require to be pure as well.
    /// </summary>
    internal static bool IsPureHook(BytecodeModule module, FletMethod? method)
    {
        if (method is not { FunctionId: >= 0 })
            return true;
        int entry = module.Functions[method.FunctionId].EntryPoint;
        // A function's extent runs to the next function's entry point, as FletLoweredModule.GetExtentEnd has it.
        int end = module.Instructions.Count;
        foreach (FletFunction function in module.Functions)
        {
            if (function.EntryPoint > entry && function.EntryPoint < end)
                end = function.EntryPoint;
        }
        for (int index = entry; index < end; index++)
        {
            if (module.Instructions[index].OpCode is not (OpCode.LoadLocal or OpCode.StoreLocal or
                OpCode.LoadConstant or OpCode.Pop or OpCode.Duplicate or OpCode.CopyValue or OpCode.GetObjectField or
                OpCode.Add or OpCode.Subtract or OpCode.Multiply or OpCode.Divide or OpCode.Remainder or
                OpCode.Negate or OpCode.Not or OpCode.Equal or OpCode.NotEqual or OpCode.Less or
                OpCode.LessOrEqual or OpCode.Greater or OpCode.GreaterOrEqual or OpCode.Jump or
                OpCode.JumpIfFalse or OpCode.ToBoolean or OpCode.CheckType or OpCode.Return))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Renders a class's `hashCode` hook and returns its name for the class table, or "NULL". The hook refuses
    /// the re-entry the virtual machine refuses: a `hashCode` that hashes its own receiver again is FLET2601.
    /// </summary>
    private string RenderHashCodeHook(FletClass definition, string name, Func<int, string?> functionName,
        StringBuilder builder) =>
        RenderHook(TryGetHashCodeHook(definition), definition, name, "hash_code", "hashCode", "int64_t", "0",
            functionName, builder);

    /// <summary>The same for the `toString` hook.</summary>
    private string RenderToStringHook(FletClass definition, string name, Func<int, string?> functionName,
        StringBuilder builder) =>
        RenderHook(TryGetToStringHook(definition), definition, name, "to_string", "toString", "FrogletValue",
            "froglet_null()", functionName, builder);

    private static string RenderHook(FletMethod? method, FletClass definition, string name, string hookName,
        string methodName, string resultType, string failed, Func<int, string?> functionName, StringBuilder builder)
    {
        if (method is null || functionName(method.FunctionId) is not { } target)
            return "NULL";
        string hook = $"{name}_{hookName}";
        builder.Append("static ").Append(resultType).Append(' ').Append(hook)
            .AppendLine("(FrogletValue self, FrogletStatus *status) {");
        builder.Append("    if (!froglet_enter_").Append(hookName).Append("(self, \"Value method '")
            .Append(definition.Name).Append('.').Append(methodName).AppendLine("' called itself recursively.\", status))");
        builder.Append("        return ").Append(failed).AppendLine(";");
        builder.Append("    ").Append(resultType).Append(" result = ").Append(target).AppendLine("(self, status);");
        builder.Append("    froglet_leave_").Append(hookName).AppendLine("(self);");
        builder.AppendLine("    return result;");
        builder.AppendLine("}");
        return hook;
    }
}
