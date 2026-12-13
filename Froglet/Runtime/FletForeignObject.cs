using Froglet.Bytecode;

namespace Froglet.Runtime;

/// <summary>
/// What answers a method call on a <see cref="FletForeignObject"/>: the link between two machines that std.plugins
/// opened (Docs/froglet/plugins.md). The calling machine hands it the call; it runs the method on the machine that owns
/// the object and gives back the result, carried across.
/// </summary>
internal interface IFletForeignInvoker
{
    /// <summary>
    /// Calls <paramref name="methodName"/> on <paramref name="receiver"/>'s object with <paramref name="arguments"/>,
    /// which belong to <paramref name="caller"/>. Answers null and the result (a value of the caller), or the error the
    /// caller reports at the call.
    /// </summary>
    FletRuntimeError? Invoke(
        FletVirtualMachine caller,
        FletForeignObject receiver,
        string methodName,
        ReadOnlySpan<FletValue> arguments,
        out FletValue result);
}

/// <summary>
/// An object of another machine, seen from this one: a plugin's object in its host, or a host's object in a plugin.
/// It has no fields here; its methods run where the object lives, through <see cref="Invoker"/>. Its class is a copy
/// of the real one's name and of the types it can be assigned to, so <c>is</c>, type checks and interface-typed
/// variables treat it as the object it stands for.
/// </summary>
internal sealed class FletForeignObject : FletObject
{
    public FletForeignObject(
        IFletObjectRuntime owner,
        FletClass classDefinition,
        IFletForeignInvoker invoker,
        FletObject target,
        int generation,
        long identity)
        : base(identity)
    {
        Owner = owner;
        ClassDefinition = classDefinition;
        Invoker = invoker;
        Target = target;
        Generation = generation;
    }

    /// <summary>A class for the objects of <paramref name="real"/> seen from another machine: no fields, no code.</summary>
    public static FletClass ProxyClassOf(FletClass real) => new(
        -1,
        real.Name,
        IsAbstract: false,
        IsInterface: false,
        IsStruct: false,
        BaseClassId: null,
        real.InterfaceNames,
        CompatibleClassIds: [],
        real.AssignableTypeNames,
        Fields: [],
        StaticFields: [],
        Constructor: null,
        Methods: [],
        StaticMethods: [],
        real.IsExported);

    public override FletClass ClassDefinition { get; }

    public override IFletObjectRuntime Owner { get; }

    public IFletForeignInvoker Invoker { get; }

    /// <summary>The object it stands for, on the machine that made it.</summary>
    public FletObject Target { get; }

    /// <summary>The generation of the plugin's code the object belongs to: a reload makes it stale.</summary>
    public int Generation { get; }

    public override FletValue GetField(int slot) => FletValue.Null;

    public override void SetField(int slot, FletValue value)
    {
    }

    public override FletObject Copy(long identity) =>
        new FletForeignObject(Owner, ClassDefinition, Invoker, Target, Generation, identity);

    public override IEnumerable<FletValue> FieldValues => [];
}
