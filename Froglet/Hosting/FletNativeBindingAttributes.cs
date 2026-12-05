namespace Froglet.Hosting;

/// <summary>Marks a static partial C# class as a generated Froglet native module.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class FletModuleAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    public string Version { get; set; } = "1.0.0";

    public FletApiVersion ApiVersion { get; set; } = FletApiVersion.V1;

    public string? InterfaceFileName { get; set; }

    /// <summary>
    /// Where the module exists (FROGLET_SPEC.md §15.4.7): platform names of §15.4.1 separated by commas or blanks
    /// (<c>"phone"</c>, <c>"windows, macos"</c>), or null for everywhere. It becomes <see cref="FletModuleInfo.Platforms"/>.
    /// </summary>
    public string? Platforms { get; set; }
}

/// <summary>Exposes a static C# method, including invariant ref parameters, as a native function.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class FletFunctionAttribute : Attribute
{
    public FletFunctionAttribute()
    {
    }

    public FletFunctionAttribute(string name)
    {
        Name = name;
    }

    public string? Name { get; }

    public bool RealTimeSafe { get; set; }

    public bool MayAllocate { get; set; } = true;

    public string? Summary { get; set; }
}

/// <summary>Declares a handle-backed or registered-object native Froglet type inside a generated module.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class FletTypeAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    public string? Summary { get; set; }
}

/// <summary>Exposes a handle factory, object factory, or CLR constructor as a native constructor.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = false, Inherited = false)]
public sealed class FletConstructorAttribute : Attribute
{
    public bool RealTimeSafe { get; set; }

    public bool MayAllocate { get; set; } = true;

    public string? Summary { get; set; }
}

/// <summary>Exposes a handle-first or registered-object C# method as a native method.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class FletMethodAttribute : Attribute
{
    public FletMethodAttribute()
    {
    }

    public FletMethodAttribute(string name)
    {
        Name = name;
    }

    public string? Name { get; }

    public bool RealTimeSafe { get; set; }

    public bool MayAllocate { get; set; } = true;

    public string? Summary { get; set; }
}

/// <summary>Exposes a handle getter or registered-object property as a native Froglet property.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class FletPropertyAttribute : Attribute
{
    public FletPropertyAttribute()
    {
    }

    public FletPropertyAttribute(string name)
    {
        Name = name;
    }

    public string? Name { get; }

    public string? Setter { get; set; }

    public bool RealTimeSafe { get; set; }

    public bool MayAllocate { get; set; } = true;

    public string? Summary { get; set; }
}

/// <summary>Declares a host-emitted native event from a static C# signature method.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class FletEventAttribute : Attribute
{
    public FletEventAttribute()
    {
    }

    public FletEventAttribute(string name)
    {
        Name = name;
    }

    public string? Name { get; }

    public bool IsRealTime { get; set; }

    public bool MayAllocate { get; set; } = true;

    public string Emitter { get; set; } = "native host";

    public string? Summary { get; set; }
}
