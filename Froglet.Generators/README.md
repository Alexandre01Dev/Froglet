# Froglet.Sdk

`Froglet.Sdk` generates strongly typed C# bindings for exported Froglet classes and globals. The local preview
package is smoke-tested with .NET SDK 10.0.103 on macOS arm64; other compiler hosts and design-time builds have not
been verified for this package.

The package automatically reads `Scripts/**/*.flet`. Projects may set `FrogletScriptRoot` and
`FrogletGeneratedNamespace` to customize discovery and generated namespaces. Set `EnableFrogletGenerator` to
`false` to disable script discovery.

The generated code requires the Froglet runtime assembly. Package consumers must reference `Froglet` separately;
`Froglet.Sdk` supplies only the analyzer and build assets.

## Implementation Status

- [x] Exported Froglet global, class, struct, static-member, runtime-handle, and `ref` proxy generation is operational.
- [x] `[FletModule]` and `[FletFunction]` generate reflection-free adapters and descriptors.
- [x] Normal builds generate deterministic `obj/Froglet/interfaces/<module>.fleti` files.
- [x] One canonical shared interface model and renderer drives generated and runtime `.fleti` output.
- [x] `[FletType]`, `[FletConstructor]`, `[FletMethod]`, `[FletProperty]`, and `[FletEvent]` are implemented.
- [ ] Registered native-object and Froglet `ref` adapters are implemented.

See `../FROGLET_DELIVERED_FEATURES.md` for delivered scope and `../FROGLET_IMPLEMENTATION_ROADMAP.md` for the ordered
generator and compiler plan.

## Native C# Bindings

The same generator assembly also turns annotated C# functions into a native Froglet module:

```csharp
using Froglet.Hosting;

[FletModule("math", Version = "1.0.0")]
public static partial class MathModule
{
    /// <summary>Clamps a value between two limits.</summary>
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static double Clamp(double value, double minimum, double maximum) =>
        Math.Clamp(value, minimum, maximum);
}
```

Register `MathModule.FrogletModule` with `FletHostBuilder`. Generated adapters support Boolean, String, Void, all
fixed-width integer types, Float32/Float64, nullable scalar values, and trailing optional parameters with
representable defaults. Unsupported signatures produce `FROGGEN` build diagnostics instead of silently becoming
`Any`.

Native types may use an explicit handle-backed surface:

```csharp
[FletType("Counter")]
public static class CounterBindings
{
    [FletConstructor]
    public static long Create(int initialValue) => CounterStore.Create(initialValue);

    [FletMethod(RealTimeSafe = true, MayAllocate = false)]
    public static int Add(long handle, int amount) => CounterStore.Add(handle, amount);

    [FletProperty("value", Setter = nameof(SetValue), RealTimeSafe = true, MayAllocate = false)]
    public static int GetValue(long handle) => CounterStore.GetValue(handle);

    public static void SetValue(long handle, int value) => CounterStore.SetValue(handle, value);
}
```

The static `[FletType]` class is nested directly in its `[FletModule]`. Its constructor returns a positive `long`
runtime handle. The first `long` argument of each method/getter/setter is the hidden receiver and does not appear in
Froglet signatures.

An ordinary registered-object class is also supported:

```csharp
[FletType("Counter")]
public sealed class Counter
{
    [FletConstructor]
    public Counter(int initialValue) => Value = initialValue;

    [FletMethod]
    public int Add(int amount) => Value += amount;

    [FletProperty]
    public int Value { get; set; }
}
```

The generator registers object instances per `FletHost` without reflection or static stores. Attributed CLR
constructors or typed factories, instance methods/properties, and registered-object parameters, returns, nullability,
and refs are mapped explicitly. The manual equivalent uses `NativeObjectType<T>`, `RegisterNativeObject`, and
`ResolveNativeObject<T>`.

A module-level `[FletEvent]` annotates a static `void` signature marker; the host owns emission and the generator never
invokes it. Canonical constructors render as `native init(...)`. Generated functions and methods may expose multiple
scalar, nullable, or registered-object C# `ref` parameters. The `.fleti` declaration preserves each `ref name: Type`.
VM and IL allocate one cell per distinct target, preserve aliases across locals/globals/fields/properties/indexes, and
write back only after success. `out`, `in`, `params`, ref constructors/events, variadic refs, and
`MayAllocate = false` ref adapters are rejected.

The generator creates runtime descriptor metadata without reflection, maps it to the dependency-free
`Froglet.InterfaceModel` contract, and embeds the rendered interface payload in the compiler-generated source.
`Froglet.Sdk.targets` writes it during ordinary builds to:

```text
obj/Froglet/interfaces/<module>.fleti
```

The file is deterministic UTF-8 without a BOM, uses LF line endings, and is rewritten only when its content changes.
Removed generated modules are removed from the output through a scoped generated-file index. Set
`FrogletNativeInterfaceOutputPath` to override the directory or `EnableFrogletNativeInterfaceGeneration` to `false`
to disable physical output. The generated file and runtime descriptor metadata use the same canonical function model
and renderer; adapter-only conversion details stay separate. The SDK package ships the interface-model assembly next
to the analyzer, and no runtime reflection or assembly scanning is used.

`FROGGEN101` through `FROGGEN105` report invalid or duplicate module/function declarations. `FROGGEN106` reports a
failure while validating or writing the generated interface payload. `FROGGEN107` through `FROGGEN114` report
invalid or duplicate native types, constructors, members, properties, and events. `FROGGEN115` reports a
contradictory real-time or allocation policy: native construction allocates its handle or registered instance and is
excluded from real-time callbacks, so `[FletConstructor]` declarations cannot claim `RealTimeSafe = true` or
`MayAllocate = false`.
