using Froglet.StandardLibrary;

namespace Froglet.Hosting;

public sealed class FletModuleBuilder
{
    private readonly List<PendingNativeFunction> _functions = [];
    private readonly List<PendingNativeMember> _members = [];
    private readonly List<PendingNativeEvent> _events = [];
    private readonly List<PendingNativeType> _types = [];

    internal FletModuleBuilder(FletModuleInfo info)
    {
        Info = info;
    }

    public FletModuleInfo Info { get; }

    internal IReadOnlyList<PendingNativeFunction> Functions => _functions;

    internal IReadOnlyList<PendingNativeMember> Members => _members;

    internal IReadOnlyList<PendingNativeEvent> Events => _events;

    internal IReadOnlyList<PendingNativeType> Types => _types;

    /// <summary>Registers a source-visible native type, including types that currently have no members.</summary>
    public void NativeType(string name, string? summary = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_types.Any(type => string.Equals(type.Name, name, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"Native type '{name}' is already registered in module '{Info.Name}'.");
        }

        _types.Add(new PendingNativeType(name, summary, null));
    }

    /// <summary>
    /// Registers a source-visible native type whose values are also values of <paramref name="supertypes"/> (other
    /// native types of the host): a parameter typed with a supertype takes them, as std.dom's Node takes an Element.
    /// </summary>
    public void NativeType(string name, string? summary, IReadOnlyList<string> supertypes)
    {
        NativeType(name, summary);
        ArgumentNullException.ThrowIfNull(supertypes);
        _types[^1] = _types[^1] with { Supertypes = [.. supertypes] };
    }

    /// <summary>Registers a source-visible native type backed by CLR object instances owned by this host.</summary>
    public void NativeObjectType<T>(string name, string? summary = null) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_types.Any(type => string.Equals(type.Name, name, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"Native type '{name}' is already registered in module '{Info.Name}'.");
        }

        _types.Add(new PendingNativeType(name, summary, new NativeObjectTypeAdapter<T>()));
    }

    /// <summary>Registers an event contract emitted by this native module.</summary>
    public void NativeEvent(string name, FletNativeEventInterface eventInterface)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(eventInterface);
        if (_events.Any(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal)))
            throw new InvalidOperationException($"Event '{name}' is already registered in module '{Info.Name}'.");

        _events.Add(new PendingNativeEvent(name, eventInterface));
    }

    public void NativeFunction(
        string name,
        int minimumArguments,
        int maximumArguments,
        FletNativeFunction implementation,
        bool realTimeSafe = false,
        bool mayAllocate = true,
        FletNativeFunctionInterface? functionInterface = null) =>
        NativeFunction(
            name,
            minimumArguments,
            maximumArguments,
            implementation,
            realTimeSafe,
            mayAllocate,
            functionInterface,
            FletStandardFunction.None);

    /// <summary>Registers a standard-library global, tagged so the compiler and typed IL recognise it.</summary>
    internal void NativeFunction(
        string name,
        int minimumArguments,
        int maximumArguments,
        FletNativeFunction implementation,
        bool realTimeSafe,
        bool mayAllocate,
        FletNativeFunctionInterface? functionInterface,
        FletStandardFunction standardFunction)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(implementation);

        if (minimumArguments < 0)
            throw new ArgumentOutOfRangeException(nameof(minimumArguments));
        if (maximumArguments < minimumArguments)
            throw new ArgumentOutOfRangeException(nameof(maximumArguments));
        ValidateFunctionInterface(minimumArguments, maximumArguments, functionInterface);
        if (_functions.Any(function => string.Equals(function.Name, name, StringComparison.Ordinal)))
            throw new InvalidOperationException($"Function '{name}' is already registered in module '{Info.Name}'.");

        _functions.Add(new PendingNativeFunction(
            name,
            minimumArguments,
            maximumArguments,
            realTimeSafe,
            mayAllocate,
            functionInterface,
            implementation,
            null,
            standardFunction));
    }

    /// <summary>
    /// Registers a native global: a name the source reads without parentheses, as a constant (<c>document</c>,
    /// <c>window</c>). Each read calls <paramref name="getter"/> with no argument, so the value may be the host's (a
    /// handle it gives out) rather than a constant of the compilation. It is a function under the hood: a backend that
    /// emits calls to natives emits it as one. It cannot be assigned.
    /// </summary>
    public void NativeGlobal(string name, string typeName, FletNativeFunction getter, string summary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        ArgumentNullException.ThrowIfNull(getter);
        if (_functions.Any(function => string.Equals(function.Name, name, StringComparison.Ordinal)))
            throw new InvalidOperationException($"Function '{name}' is already registered in module '{Info.Name}'.");
        _functions.Add(new PendingNativeFunction(name, 0, 0, RealTimeSafe: false, MayAllocate: true,
            new FletNativeFunctionInterface(summary, typeName, []), getter, null, FletStandardFunction.None,
            IsGlobalValue: true));
    }

    /// <summary>Registers the single constructor callable for a native type.</summary>
    public void NativeConstructor(
        string typeName,
        int minimumArguments,
        int maximumArguments,
        FletNativeFunction implementation,
        bool realTimeSafe = false,
        bool mayAllocate = true,
        FletNativeFunctionInterface? constructorInterface = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        ArgumentNullException.ThrowIfNull(implementation);
        if (minimumArguments < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumArguments));
        }
        if (maximumArguments < minimumArguments)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumArguments));
        }
        ValidateFunctionInterface(minimumArguments, maximumArguments, constructorInterface);
        if (constructorInterface is not null &&
            !string.Equals(constructorInterface.ReturnTypeName, typeName, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The native constructor interface return type must match typeName.",
                nameof(constructorInterface));
        }
        if (_functions.Any(function => string.Equals(function.Name, typeName, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                $"Constructor or function '{typeName}' is already registered in module '{Info.Name}'.");
        }
        EnsureNativeType(typeName);

        _functions.Add(new PendingNativeFunction(
            typeName,
            minimumArguments,
            maximumArguments,
            realTimeSafe,
            mayAllocate,
            constructorInterface,
            implementation,
            typeName));
    }

    /// <summary>The registration check alone, for tests of the interface rules.</summary>
    internal static void ValidateForTests(int minimumArguments, int maximumArguments,
        FletNativeFunctionInterface functionInterface) =>
        ValidateFunctionInterface(minimumArguments, maximumArguments, functionInterface);

    private static void ValidateFunctionInterface(
        int minimumArguments,
        int maximumArguments,
        FletNativeFunctionInterface? functionInterface)
    {
        if (functionInterface is null)
            return;

        // Reified type parameters arrive as hidden leading arguments, which the counts include.
        int hidden = functionInterface.TypeParameters.Count;
        int requiredParameters = functionInterface.Parameters.Count(parameter => !parameter.IsOptional) + hidden;
        if (requiredParameters != minimumArguments)
        {
            throw new ArgumentException(
                "The native interface required parameter count must match minimumArguments.",
                nameof(functionInterface));
        }
        if (!functionInterface.IsVariadic && functionInterface.Parameters.Count + hidden != maximumArguments)
        {
            throw new ArgumentException(
                "The native interface parameter count must match maximumArguments.",
                nameof(functionInterface));
        }
        if (functionInterface.IsVariadic && maximumArguments != int.MaxValue)
        {
            throw new ArgumentException(
                "A variadic native interface requires maximumArguments to be int.MaxValue.",
                nameof(functionInterface));
        }
    }

    /// <summary>Registers a readable member on a Froglet built-in or native type.</summary>
    public void NativeProperty(
        string typeName,
        string name,
        FletNativeFunction getter,
        bool realTimeSafe = false,
        bool mayAllocate = true,
        FletNativeMemberInterface? memberInterface = null,
        FletNativeFunction? setter = null) =>
        AddNativeMember(
            typeName,
            name,
            NativeMemberKind.Property,
            0,
            0,
            getter,
            realTimeSafe,
            mayAllocate,
            memberInterface,
            setter);

    /// <summary>Registers a callable member on a Froglet built-in or native type.</summary>
    public void NativeMethod(
        string typeName,
        string name,
        int minimumArguments,
        int maximumArguments,
        FletNativeFunction implementation,
        bool realTimeSafe = false,
        bool mayAllocate = true,
        FletNativeMemberInterface? memberInterface = null) =>
        AddNativeMember(
            typeName,
            name,
            NativeMemberKind.Method,
            minimumArguments,
            maximumArguments,
            implementation,
            realTimeSafe,
            mayAllocate,
            memberInterface,
            null);

    private void AddNativeMember(
        string typeName,
        string name,
        NativeMemberKind kind,
        int minimumArguments,
        int maximumArguments,
        FletNativeFunction implementation,
        bool realTimeSafe,
        bool mayAllocate,
        FletNativeMemberInterface? memberInterface,
        FletNativeFunction? setter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(implementation);
        EnsureNativeType(typeName);

        if (minimumArguments < 0)
            throw new ArgumentOutOfRangeException(nameof(minimumArguments));
        if (maximumArguments < minimumArguments)
            throw new ArgumentOutOfRangeException(nameof(maximumArguments));
        ValidateMemberInterface(kind, minimumArguments, maximumArguments, memberInterface);
        if (_members.Any(member =>
                string.Equals(member.TypeName, typeName, StringComparison.Ordinal) &&
                string.Equals(member.Name, name, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                $"Member '{typeName}.{name}' is already registered in module '{Info.Name}'.");
        }

        _members.Add(new PendingNativeMember(
            typeName,
            name,
            kind,
            minimumArguments,
            maximumArguments,
            realTimeSafe,
            mayAllocate,
            memberInterface,
            implementation,
            setter));
    }

    private void EnsureNativeType(string typeName)
    {
        if (_types.All(type => !string.Equals(type.Name, typeName, StringComparison.Ordinal)))
        {
            _types.Add(new PendingNativeType(typeName, null, null));
        }
    }

    private static void ValidateMemberInterface(
        NativeMemberKind kind,
        int minimumArguments,
        int maximumArguments,
        FletNativeMemberInterface? memberInterface)
    {
        if (memberInterface is null)
        {
            return;
        }

        if (kind == NativeMemberKind.Property && memberInterface.Parameters.Count != 0)
        {
            throw new ArgumentException("A native property interface cannot declare parameters.",
                nameof(memberInterface));
        }

        int requiredParameters = memberInterface.Parameters.Count(parameter => !parameter.IsOptional);
        if (requiredParameters != minimumArguments)
        {
            throw new ArgumentException(
                "The native member interface required parameter count must match minimumArguments.",
                nameof(memberInterface));
        }
        if (!memberInterface.IsVariadic && memberInterface.Parameters.Count != maximumArguments)
        {
            throw new ArgumentException(
                "The native member interface parameter count must match maximumArguments.",
                nameof(memberInterface));
        }
        if (memberInterface.IsVariadic && maximumArguments != int.MaxValue)
        {
            throw new ArgumentException(
                "A variadic native member interface requires maximumArguments to be int.MaxValue.",
                nameof(memberInterface));
        }
    }

    internal sealed record PendingNativeFunction(
        string Name,
        int MinimumArguments,
        int MaximumArguments,
        bool RealTimeSafe,
        bool MayAllocate,
        FletNativeFunctionInterface? Interface,
        FletNativeFunction Implementation,
        string? DeclaringTypeName,
        FletStandardFunction StandardFunction = FletStandardFunction.None,
        bool IsGlobalValue = false);

    internal sealed record PendingNativeMember(
        string TypeName,
        string Name,
        NativeMemberKind Kind,
        int MinimumArguments,
        int MaximumArguments,
        bool RealTimeSafe,
        bool MayAllocate,
        FletNativeMemberInterface? Interface,
        FletNativeFunction Implementation,
        FletNativeFunction? Setter);

    internal sealed record PendingNativeEvent(string Name, FletNativeEventInterface Interface);

    internal sealed record PendingNativeType(
        string Name,
        string? Summary,
        INativeObjectTypeAdapter? ObjectAdapter)
    {
        public IReadOnlyList<string> Supertypes { get; init; } = [];
    }
}
