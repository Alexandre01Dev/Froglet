using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// Maps of keys of any kind in a unit where a class defines `equals` or `hashCode`: the virtual machine runs
/// those hooks to hash and compare an instance used as a key, so the native map runs them too, exactly when
/// FletOrderedTable does (froglet-rt-text.h, "Keys under `equals` and `hashCode` hooks").
/// </summary>
/// <remarks>
/// <para>
/// Exactness rests on three things the compiler checks. Every `equals` and `hashCode` hook of the unit is
/// pure — it reads its locals and fields and computes, but calls nothing and stores nothing — so a hook can
/// neither change a map in the middle of a probe nor tell how many times it ran. A key's static type admits
/// only keys whose hash the runtime reproduces: an instance hashed through its `hashCode` or by identity, never
/// one whose class has `equals` without `hashCode` (the virtual machine hashes it by an identity number C does
/// not keep), and never a struct, record or enum that could hold an instance with a hook (hashed structurally,
/// by FletHashing). And no key is removed from such a map, since after a removal the two tables reuse freed
/// slots differently and would visit keys with one hash in different orders.
/// </para>
/// <para>
/// A key whose static type cannot be an instance never runs a hook — the virtual machine compares an instance
/// only with an instance of its own class — so a String or Int key is accepted whatever the map holds.
/// </para>
/// </remarks>
internal sealed partial class CFunctionEmitter
{
    private bool? _keyHooksArePure;

    /// <summary>Whether a map's keys are hashed and compared under the unit's `equals` and `hashCode` hooks.</summary>
    private bool HooksKeys(CValueModel.MapLayout layout) =>
        layout.AnyKeys && objects is not null && module.Classes.Any(definition =>
            definition.FindMethod("equals") is not null || definition.FindMethod("hashCode") is not null);

    /// <summary>
    /// Whether a key of this static type can go into, or be looked up in, a map whose keys run hooks: null
    /// when it can, the refusal otherwise.
    /// </summary>
    private FletCFallbackReason? RefuseHookedKey(IlValueType type)
    {
        if (!KeyHooksArePure)
            return HookedKeyRefusal("in a unit whose `equals` or `hashCode` hooks call or store: the native map " +
                "would run them a different number of times than the virtual machine");
        // A scalar or a String is no instance and holds none, whatever names its type.
        if (type.IsString || type.IsBoolean || type.IsNumeric || type.IsNull)
            return null;
        if (KeyHashRefusal(type.DynamicTypeName) is { } why)
            return HookedKeyRefusal(why);
        return null;
    }

    private static FletCFallbackReason HookedKeyRefusal(string why) => new(
        "FLETC1511", $"The C backend does not emit a map key under `equals` or `hashCode` hooks {why}.");

    /// <summary>
    /// Why a key of this written type would be hashed in a way the native runtime does not reproduce, or null.
    /// Lists, maps and functions are hashed and compared by identity, so what they hold never reaches a hook.
    /// </summary>
    private string? KeyHashRefusal(string? typeName)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<(string? Name, bool Inside)> pending = new();
        pending.Push((typeName, false));
        while (pending.Count > 0)
        {
            (string? raw, bool inside) = pending.Pop();
            string name = raw is null ? FletTypeFacts.Any : raw.TrimEnd('?');
            if (!seen.Add((inside ? "inside:" : "") + name))
                continue;
            if (name == FletTypeFacts.String || name == "Null" || CValueModel.TryGetDynamicScalarType(module, name) is not null ||
                name == FletTypeFacts.Map || name == "List" || FletTypeFacts.TryGetListElementType(name, out _) ||
                FletTypeFacts.TryGetMapTypes(name, out _, out _) || FletTypeFacts.IsFunctionType(name))
                continue;

            if (CObjectModel.TryResolveClass(module, name) is { } target)
            {
                IEnumerable<FletClass> classes = target.IsStruct ? [target] : objects!.ConcreteClassesOf(target);
                foreach (FletClass candidate in classes)
                {
                    if (ClassKeyRefusal(candidate, inside) is { } why)
                        return why;
                }
                continue;
            }
            if (CValueModel.TryResolveRecordId(module, name, out int record))
            {
                foreach (FletRecordFieldDefinition field in module.Records[record].Fields)
                    pending.Push((field.RuntimeTypeName ?? field.TypeName, true));
                continue;
            }
            int generic = name.IndexOf('<');
            string bare = generic > 0 ? name[..generic] : name;
            if (module.Enums.FirstOrDefault(definition => definition.Name == bare) is { } enumeration)
            {
                // A generic enum's payloads name its type parameters, which stand for anything.
                foreach (FletEnumVariantDefinition variant in enumeration.Variants)
                {
                    foreach (string payload in variant.RuntimePayloadTypes ?? variant.PayloadTypes)
                        pending.Push((generic > 0 ? null : payload, true));
                }
                continue;
            }

            // Any, or a type this walk does not know: every instance, record and enum the unit can make.
            foreach (FletClass candidate in module.Classes)
            {
                if (!candidate.IsInterface && !candidate.IsAbstract && ClassKeyRefusal(candidate, inside) is { } why)
                    return why;
            }
            foreach (FletRecordDefinition definition in module.Records)
                pending.Push((definition.Name, true));
            foreach (FletEnumDefinition definition in module.Enums)
                pending.Push((definition.Name, true));
        }
        return null;
    }

    private string? ClassKeyRefusal(FletClass candidate, bool inside)
    {
        bool equals = candidate.FindMethod("equals") is not null;
        bool hashCode = candidate.FindMethod("hashCode") is not null;
        if (candidate.IsStruct)
            return $"for a key that can be the struct '{candidate.Name}', which the virtual machine hashes field by field";
        if (!equals && !hashCode)
            return null;
        if (inside)
            return $"for a record or enum key that can hold a '{candidate.Name}', which the virtual machine hashes " +
                "field by field";
        if (objects!.TryGetHashCodeHook(candidate) is null)
            return $"for a key that can be a '{candidate.Name}', whose `equals` has no `fun hashCode(): Int` beside it: " +
                "the virtual machine hashes it by an identity number the native runtime does not keep";
        return null;
    }

    /// <summary>Whether every `equals` and `hashCode` hook of the unit is pure (see the remarks).</summary>
    private bool KeyHooksArePure => _keyHooksArePure ??= module.Classes.All(definition =>
        CObjectModel.IsPureHook(module, definition.FindMethod("equals")) &&
        CObjectModel.IsPureHook(module, definition.FindMethod("hashCode")));

    /// <summary>
    /// Whether an equality the unit runs can only run pure hooks: true without an `equals` hook. An impure hook
    /// can change a map, so a lookup remembered across it would be stale.
    /// </summary>
    private bool EqualityKeepsMapLookups => !HasEqualityHooks || KeyHooksArePure;

    /// <summary>Whether a `str` or `print` can display an instance, and so run its `toString` hook.</summary>
    private bool DisplayCanRunHooks(Instruction instruction, int depth) =>
        objects is not null && _currentState is { } state &&
        module.Classes.Any(definition => definition.FindMethod("toString") is not null) &&
        DisplaysAnObject(state, depth, instruction.Operand2);
}
