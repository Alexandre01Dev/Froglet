using Froglet.Hosting;

namespace Froglet.GeneratorIntegration;

[FletModule("generated.math", Version = "1.2.3")]
public static partial class GeneratedNativeMathModule
{
    private static int _remembered;

    /// <summary>Clamps a value between two limits.</summary>
    /// <param name="value">Value to clamp.</param>
    /// <param name="minimum">Lower inclusive limit.</param>
    /// <param name="maximum">Upper inclusive limit.</param>
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static double Clamp(double value, double minimum, double maximum) =>
        Math.Clamp(value, minimum, maximum);

    /// <summary>Adds an optional offset.</summary>
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static int AddOffset(int value, int offset = 10) => value + offset;

    /// <summary>Returns a value only when requested.</summary>
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static int? Maybe(bool present, int value) => present ? value : null;

    /// <summary>Returns the provided text.</summary>
    [FletFunction]
    public static string? Echo(string? text = null) => text;

    /// <summary>Adds values using every supported fixed-width numeric adapter.</summary>
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static long ScalarChecksum(
        sbyte int8,
        byte uint8,
        short int16,
        ushort uint16,
        int int32,
        uint uint32,
        long int64,
        ulong uint64,
        float float32,
        double float64) =>
        (long)int8 + uint8 + int16 + uint16 + int32 + uint32 + int64 + checked((long)uint64) +
        (long)float32 + (long)float64;

    /// <summary>Stores a value and returns no value.</summary>
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static void Remember(int value)
    {
        _remembered = value;
    }

    /// <summary>Returns the last remembered value.</summary>
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static int Remembered() => _remembered;

    /// <summary>Adds an amount through an invariant Froglet ref argument.</summary>
    /// <param name="value">Value updated in place.</param>
    /// <param name="amount">Amount added to the referenced value.</param>
    [FletFunction]
    public static void AddRef(ref int value, int amount)
    {
        value += amount;
    }

    /// <summary>Mutates two references while preserving CLR alias semantics.</summary>
    [FletFunction]
    public static void AccumulateRefs(ref int first, ref int second)
    {
        first += 1;
        second += first;
    }

    /// <summary>Returns the same registered counter instance.</summary>
    [FletFunction]
    public static ManagedCounter EchoCounter(ManagedCounter counter) => counter;

    /// <summary>Returns an optional registered counter instance.</summary>
    [FletFunction]
    public static ManagedCounter? MaybeCounter(ManagedCounter? counter) => counter;

    /// <summary>Replaces a registered counter through an invariant object ref.</summary>
    [FletFunction]
    public static void ReplaceCounter(ref ManagedCounter counter)
    {
        counter = new ManagedCounter(counter.Value + 1);
    }

    /// <summary>Runs one generated native counter tick.</summary>
    /// <param name="step">Amount added during the tick.</param>
    // Signature marker only: the native host owns event emission.
    [FletEvent("generated.math.tick", IsRealTime = true, MayAllocate = false)]
    public static void Tick(int step)
    {
        _ = step;
    }

    /// <summary>A handle-backed counter exposed without runtime reflection.</summary>
    [FletType("GeneratedCounter")]
    public static class CounterBindings
    {
        private static readonly Dictionary<long, int> Values = new();
        private static long _nextHandle;

        /// <summary>Creates a counter with an initial value.</summary>
        /// <param name="initialValue">Initial counter value.</param>
        [FletConstructor]
        public static long Create(int initialValue)
        {
            long handle = ++_nextHandle;
            Values.Add(handle, initialValue);
            return handle;
        }

        /// <summary>Adds an amount and returns the updated value.</summary>
        /// <param name="handle">Native counter handle.</param>
        /// <param name="amount">Amount to add.</param>
        [FletMethod(RealTimeSafe = true, MayAllocate = false)]
        public static int Add(long handle, int amount)
        {
            int value = Values[handle] + amount;
            Values[handle] = value;
            return value;
        }

        /// <summary>Adds the counter value through an invariant Froglet ref argument.</summary>
        /// <param name="handle">Native counter handle.</param>
        /// <param name="value">Value updated in place.</param>
        [FletMethod]
        public static void AddTo(long handle, ref int value)
        {
            value += Values[handle];
        }

        /// <summary>Gets or sets the current counter value.</summary>
        [FletProperty("value", Setter = nameof(SetValue), RealTimeSafe = true, MayAllocate = false)]
        public static int GetValue(long handle) => Values[handle];

        public static void SetValue(long handle, int value)
        {
            Values[handle] = value;
        }
    }

    /// <summary>A counter backed directly by a registered CLR object.</summary>
    [FletType("ManagedCounter")]
    public sealed class ManagedCounter
    {
        /// <summary>Creates a registered counter.</summary>
        [FletConstructor]
        public ManagedCounter(int initialValue)
        {
            Value = initialValue;
        }

        /// <summary>Adds an amount and returns the updated value.</summary>
        [FletMethod(RealTimeSafe = true, MayAllocate = false)]
        public int Add(int amount)
        {
            Value += amount;
            return Value;
        }

        /// <summary>Mutates two references using this counter value.</summary>
        [FletMethod]
        public void Accumulate(ref int first, ref int second)
        {
            first += Value;
            second += first;
        }

        /// <summary>Gets or sets the current counter value.</summary>
        [FletProperty(RealTimeSafe = true, MayAllocate = false)]
        public int Value { get; set; }
    }
}

public static class GeneratedNativeModuleFactory
{
    public static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(GeneratedNativeMathModule.FrogletModule)
        .Build();
}
