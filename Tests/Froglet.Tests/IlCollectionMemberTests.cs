using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The standard members of Deque, Set, SlotMap, PriorityQueue and Map, and Map and SlotMap indexing, which typed IL
/// calls directly on the runtime collection (DynamicMethodEmitter.Collections.cs): the results and the errors of the
/// virtual machine, a deque leaving its Int form, Int and Float keys that are equal, and a host's own member of the
/// same name still called.
/// </summary>
public sealed class IlCollectionMemberTests
{
    [Theory]
    [InlineData("""
        Deque<Int> queue = Deque<Int>();
        Int i = 0;
        while (i < 40) {
            queue.pushBack(i);
            if (i % 3 == 0) { queue.pushFront(i * 2); }
            if (queue.length > 6) { print(queue.popFront() - queue.popBack()); }
            i += 1;
        }
        print(queue, queue.length, queue[0], queue[queue.length - 1]);
        queue[1] = 99;
        Int sum = 0;
        for (v in queue) { sum += v; }
        print(sum);
        while (queue.length > 0) { sum += queue.popBack(); }
        print(sum, queue.length, queue);
        queue.pushFront(5);
        print(queue.popBack(), queue.length);
        Deque<Any> mixed = Deque<Any>();
        mixed.pushBack(1);
        mixed.pushBack(2);
        mixed.pushFront("zero");
        mixed.pushBack(3.5);
        mixed[1] = 7;
        print(mixed, mixed.popFront(), mixed.popBack(), mixed.popFront(), mixed.length);
        Deque<Any> later = Deque<Any>();
        later.pushFront(1);
        later.pushFront(2);
        later[0] = "two";
        print(later, later.popFront(), later.popFront(), later.length);
        Deque<Float> floats = Deque<Float>();
        floats.pushBack(1);
        floats.pushBack(2.5);
        print(floats.popFront(), floats.popFront());
        """)]
    [InlineData("""
        Set<Int> seen = Set<Int>();
        Int checksum = 0;
        Int removed = 0;
        Int i = 0;
        while (i < 300) {
            Int value = (i * 7919) % 64;
            if (seen.add(value)) { checksum += value; }
            if (seen.contains(value / 2)) { checksum += 1; }
            if (i % 5 == 0 && seen.remove((i * 31) % 64)) { removed += 1; }
            i += 1;
        }
        for (value in seen) { checksum += value; }
        print(checksum, removed, seen.length, seen);
        Set<String> words = Set<String>();
        print(words.add("frog"), words.add("frog"), words.contains("frog"), words.contains("toad"),
            words.remove("frog"), words.remove("frog"), words.length);
        Set<Any> numbers = Set<Any>();
        numbers.add(1);
        print(numbers.contains(1.0), numbers.add(1.0), numbers.length, numbers.contains("1"), numbers.add(-0.0),
            numbers.contains(0), numbers);
        Set<Any> floats = Set<Any>();
        floats.add(2.0);
        floats.add(2.5);
        print(floats.contains(2), floats.add(2), floats.remove(2), floats.contains(2.0), floats, floats.length);
        Map<Any, String> keyed = Map<Any, String>();
        keyed[3.0] = "float";
        keyed[3] = "int";
        keyed[9007199254740993] = "big";
        print(keyed, keyed[3.0], keyed.containsKey(3), keyed.remove(3), keyed.containsKey(3.0),
            keyed[9007199254740993], keyed.length);
        """)]
    [InlineData("""
        SlotMap<Int> slots = SlotMap<Int>();
        List<Int> handles = [];
        Int checksum = 0;
        Int i = 0;
        while (i < 100) {
            Int handle = slots.insert(i);
            handles.add(handle);
            Int probe = handles[(i * 7) % handles.length];
            if (slots.contains(probe)) { checksum += slots[probe]; }
            if (slots.get(probe) == null) { checksum += 1000; }
            if (slots.length > 10) { slots.remove(handles[i - 10]); }
            i += 1;
        }
        print(checksum, slots.length, slots.set(handles[99], 7), slots.set(handles[0], 7), slots[handles[99]]);
        for (value in slots) { checksum += value; }
        print(checksum, slots.get(0) ?? -1, slots.contains(0), slots.remove(0), slots.remove(handles[99]),
            slots.remove(handles[99]), slots.length);
        SlotMap<String> names = SlotMap<String>();
        Int frog = names.insert("frog");
        print(names[frog], names.get(frog) ?? "none", names.set(frog, "toad"), names[frog]);
        SlotMap<Any> mixed = SlotMap<Any>();
        Int one = mixed.insert(1);
        Int two = mixed.insert(2);
        Int three = mixed.insert(3);
        mixed.remove(one);
        mixed.set(two, "two");
        Int four = mixed.insert(4.5);
        print(mixed, mixed[two], mixed[three], mixed[four], mixed.get(one) ?? "gone", mixed.length);
        SlotMap<Any> late = SlotMap<Any>();
        Int first = late.insert(10);
        late.insert("text");
        print(late[first], late.get(first), late.contains(first));
        """)]
    [InlineData("""
        PriorityQueue<Int> queue = PriorityQueue<Int>();
        Int seed = 12345;
        Int checksum = 0;
        Int i = 0;
        while (i < 300) {
            seed = (seed * 1103515245 + 12345) % 2147483648;
            queue.push(i, seed % 10);
            if (queue.length > 16) { checksum += queue.pop() * (i % 7); }
            i += 1;
        }
        print(checksum, queue.peek(), queue.length);
        queue.push(-1, 2.5);
        queue.push(-2, -0.5);
        String order = "";
        while (queue.length > 0) { order += str(queue.pop()) + " "; }
        print(order);
        PriorityQueue<String> tasks = PriorityQueue<String>();
        tasks.push("later", 2);
        tasks.push("first", 1);
        tasks.push("also first", 1);
        print(tasks.peek(), tasks.pop(), tasks.pop(), tasks.pop(), tasks.length);
        PriorityQueue<Any> mixed = PriorityQueue<Any>();
        mixed.push(3, 1);
        mixed.push(4, 0);
        mixed.push("tie", 1);
        mixed.push(5, 1);
        print(mixed, mixed.pop(), mixed.pop(), mixed.pop(), mixed.pop(), mixed.length);
        """)]
    [InlineData("""
        Map<Int, Int> counts = Map<Int, Int>();
        Int i = 0;
        while (i < 500) {
            Int key = (i * 7) % 64;
            if (counts.containsKey(key)) { counts[key] = counts[key] + 1; } else { counts[key] = 1; }
            i += 1;
        }
        Int checksum = 0;
        for (key in counts) { checksum += key * counts[key]; }
        print(checksum, counts.length, counts.get(3) ?? -1, counts.get(1000) ?? -1, counts.remove(3),
            counts.remove(3), counts.length);
        counts[5] += 10;
        print(counts[5]);
        Map<String, Int> totals = Map<String, Int>();
        i = 0;
        while (i < 300) {
            String key = "k" + str(i % 16);
            if (totals.containsKey(key)) { totals[key] = totals[key] + i % 7; } else { totals[key] = i % 7; }
            i += 1;
        }
        Int sum = 0;
        for (key in totals) { sum += totals[key] * key.length; }
        print(sum, totals);
        Map<Any, String> mixed = Map<Any, String>();
        mixed[1] = "int";
        mixed[1.0] = "float";
        mixed["1"] = "string";
        print(mixed, mixed.length, mixed[1], mixed[1.0], mixed.get(2) ?? "none");
        """)]
    [InlineData("""
        enum Key { WORLD, FROG }
        Map<Key, String> greetings = {};
        greetings[Key.WORLD] = "Hello world";
        greetings[Key.FROG] = "Hello frog";
        for (key in greetings) { print(key, greetings[key]); }
        Map<Float, Int> halves = Map<Float, Int>();
        halves[0.5] = 1;
        halves[1.5] = 3;
        for (key in halves) { print(key, halves[key] + 1); }
        for (key, value in halves) { print(key, value + 1); }
        SortedMap<Float, String> laps = SortedMap<Float, String>();
        laps[83.4] = "toad";
        laps[79.9] = "frog";
        for (time in laps) { print(time, laps[time]); }
        """)]
    [InlineData("""
        SortedMap<Int, String> track = SortedMap<Int, String>();
        track[1200] = "bridge";
        track[0] = "start";
        track[2500] = "finish";
        print(track.get(1200) ?? "none", track.get(5) ?? "none", track.containsKey(0), track.floor(1530) ?? -1,
            track.ceiling(1530) ?? -1, track.floor(-1) ?? -1, track.ceiling(3000) ?? -1);
        print(track.remove(0), track.remove(0), track.length, track);
        PersistentMap<Int, Int> first = PersistentMap<Int, Int>();
        var second = first.set(1, 10).set(2, 20);
        var third = second.remove(1);
        print(first.length, second.length, third.length, second.get(1) ?? -1, third.get(1) ?? -1,
            third.containsKey(2), third.containsKey(1), second);
        PersistentList<Int> items = PersistentList<Int>();
        var more = items.add(1).add(2).add(3);
        var changed = more.set(-1, 30).set(0, 10);
        print(items.length, more, changed, changed.length, changed[2]);
        """)]
    [InlineData("""
        Int low = -9223372036854775807 - 1;
        Int high = 9223372036854775807;
        Set<Int> edges = Set<Int>();
        print(edges.add(low), edges.add(high), edges.add(-1), edges.add(0), edges.add(low), edges.contains(low),
            edges.contains(high), edges.contains(-2), edges.remove(-1), edges.remove(-1), edges.length);
        edges.add(-1);
        print(edges);
        Map<Int, Int> scores = Map<Int, Int>();
        scores[low] = 1;
        scores[high] = 2;
        scores[-5] = 3;
        scores[low] += 10;
        print(scores[low], scores.get(high) ?? 0, scores.containsKey(-5), scores.remove(low), scores.remove(low));
        scores[low] = 4;
        for (key, value in scores) { print(key, value); }
        Map<Any, Int> later = Map<Any, Int>();
        later[2] = 20;
        later[1] = 10;
        later[3] = 30;
        later.remove(1);
        print(later[2.0], later.containsKey(3.0), later.containsKey(2.5), later.get("2") ?? -1, later);
        later[3.0] = 33;
        later["two"] = 2;
        later[1] = 11;
        print(later, later[2], later["two"], later[3], later.length);
        Set<Any> grown = Set<Any>();
        Int i = 0;
        while (i < 200) { grown.add(i * 1000003 - 100000000); i += 1; }
        i = 0;
        while (i < 200) {
            if (i % 3 != 0) { grown.remove(i * 1000003 - 100000000); }
            i += 1;
        }
        print(grown.length, grown.contains(-100000000.0), grown.add("text"), grown.contains(-100000000));
        Int sum = 0;
        for (value in grown) { if (value != "text") { sum += value; } }
        print(sum);
        """)]
    public void CollectionMembers_AgreeWithTheVm(string source) => IlTypedRepresentationTests.AssertSameAsVm(source);

    [Theory]
    [InlineData("""
        Deque<Int> queue = Deque<Int>();
        print(queue.popFront());
        """, "FLET2507")]
    [InlineData("""
        Deque<Int> queue = Deque<Int>();
        queue.pushBack(1);
        print(queue.popBack());
        print(queue.popBack());
        """, "FLET2507")]
    [InlineData("""
        Deque<Any> queue = Deque<Any>();
        queue.pushBack("one");
        print(queue.popFront());
        print(queue.popFront());
        """, "FLET2507")]
    [InlineData("""
        PriorityQueue<Int> queue = PriorityQueue<Int>();
        print(queue.pop());
        """, "FLET2507")]
    [InlineData("""
        PriorityQueue<Int> queue = PriorityQueue<Int>();
        print(queue.peek());
        """, "FLET2507")]
    [InlineData("""
        PriorityQueue<Int> queue = PriorityQueue<Int>();
        Float big = 100000000000000000000.0;
        Float infinity = big * big * big * big * big * big * big * big * big * big * big * big * big * big * big * big;
        queue.push(1, infinity - infinity);
        """, "FLET3002")]
    [InlineData("""
        Map<Int, Int> counts = Map<Int, Int>();
        counts[1] = 2;
        print(counts[3]);
        """, "FLET2502")]
    [InlineData("""
        Map<String, Int> counts = Map<String, Int>();
        counts["a"] = 2;
        print(counts["b"] + 1);
        """, "FLET2502")]
    [InlineData("""
        SlotMap<Int> slots = SlotMap<Int>();
        Int handle = slots.insert(5);
        slots.remove(handle);
        print(slots[handle]);
        """, "FLET2509")]
    [InlineData("""
        Set<Int> seen = Set<Int>();
        seen.add(1);
        seen.add(2);
        for (value in seen) { seen.add(value + 10); }
        """, "FLET2504")]
    [InlineData("""
        Deque<Int> queue = Deque<Int>();
        queue.pushBack(1);
        for (value in queue) { queue.pushBack(value); }
        """, "FLET2504")]
    [InlineData("""
        Map<Int, Int> counts = Map<Int, Int>();
        counts[1] = 1;
        for (key in counts) { counts[key + 100] = 1; }
        """, "FLET2504")]
    [InlineData("""
        SlotMap<Int> slots = SlotMap<Int>();
        slots.insert(1);
        for (value in slots) { slots.insert(value); }
        """, "FLET2504")]
    [InlineData("""
        PersistentList<Int> items = PersistentList<Int>();
        print(items.add(1).set(1, 2));
        """, "FLET2501")]
    [InlineData("""
        PersistentList<Int> items = PersistentList<Int>();
        print(items.add(1).set(-2, 2));
        """, "FLET2501")]
    [InlineData("""
        Set<Int> seen = Set<Int>();
        seen.add(1);
        seen.add(2);
        for (value in seen) { seen.add(value + 10); }
        """, "FLET2504")]
    [InlineData("""
        Map<Int, Int> counts = Map<Int, Int>();
        counts[1] = 1;
        counts[2] = 2;
        for (key in counts) { counts.remove(2); }
        """, "FLET2504")]
    public void CollectionMemberErrors_FailLikeTheVm(string source, string code)
    {
        Assert.Equal(code, RunVm(source, CreateHost(TextWriter.Null)));
        IlTypedRepresentationTests.AssertSameAsVm(source);
    }

    /// <summary>
    /// An Int read from a collection as a long keeps checked arithmetic: the virtual machine's FLET2003 is typed IL's
    /// <see cref="OverflowException"/>, which the IL tier reports under that code.
    /// </summary>
    [Theory]
    [InlineData("""
        Map<Int, Int> counts = Map<Int, Int>();
        counts[1] = 9223372036854775807;
        counts[1] = counts[1] + 1;
        """)]
    [InlineData("""
        Deque<Int> queue = Deque<Int>();
        queue.pushBack(9223372036854775807);
        print(queue.popFront() + 1);
        """)]
    [InlineData("""
        PriorityQueue<Int> queue = PriorityQueue<Int>();
        queue.push(9223372036854775807, 1);
        print(queue.pop() + 1);
        """)]
    public void AnIntReadFromACollection_StillOverflows(string source)
    {
        FletHost host = CreateHost(TextWriter.Null);
        Assert.Equal("FLET2003", RunVm(source, host));
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule module = il.Module!;
        Exception failure = Assert.ThrowsAny<Exception>(module.Initialize);
        Exception cause = failure is System.Reflection.TargetInvocationException { InnerException: { } inner }
            ? inner
            : failure;
        Assert.True(cause is OverflowException || cause.Message.StartsWith("FLET2003", StringComparison.Ordinal),
            cause.ToString());
    }

    /// <summary>
    /// A host without the standard library that registers its own Deque, Set and Map members: typed IL calls them,
    /// as the virtual machine does, rather than the standard ones it would otherwise call directly.
    /// </summary>
    [Fact]
    public void AHostsOwnCollectionMembers_AreStillCalled()
    {
        const string Source = """
            fun kernel(iterations: Int): Int {
                Deque<Int> queue = Deque<Int>();
                Set<Int> seen = Set<Int>();
                Map<Int, Int> counts = Map<Int, Int>();
                queue.pushBack(iterations);
                Int total = queue.popFront() + queue.length;
                if (seen.add(3)) { total += 100; }
                if (counts.remove(4)) { total += 1000; }
                return total;
            }
            """;
        FletHost host = new FletHostBuilder().AddModule(new OwnCollectionsModule(), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create(Source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        FletExecutionResult vmResult = vm.InvokeFunction("kernel", [FletValue.FromInteger(5)]);
        Assert.True(vmResult.IsSuccess, vmResult.Error?.ToString());

        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        long ilResult = il.Function!.CreateDelegate<Func<long, long>>()(5);

        Assert.Equal(42 + 7 + 100 + 1000, vmResult.Value.AsInteger());
        Assert.Equal(vmResult.Value.AsInteger(), ilResult);
    }

    private static string? RunVm(string source, FletHost host)
    {
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletExecutionResult result = new FletVirtualMachine(compilation.Module!, host).Execute();
        return result.IsSuccess ? null : result.Error!.Code;
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true).Build();

    /// <summary>Deque, Set and Map members that answer differently from the standard ones.</summary>
    private sealed class OwnCollectionsModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("owncollections", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeMethod(FletTypeFacts.Deque, "pushBack", 1, 1, Ignore, false, false,
                Method(FletTypeFacts.Void, Parameter("value")));
            module.NativeMethod(FletTypeFacts.Deque, "popFront", 0, 0,
                (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromInteger(42)),
                false, false, Method(FletTypeFacts.Any));
            module.NativeProperty(FletTypeFacts.Deque, "length",
                (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromInteger(7)),
                true, false, new FletNativeMemberInterface("Seven.", FletTypeFacts.Int));
            module.NativeMethod(FletTypeFacts.Set, "add", 1, 1,
                (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.True),
                false, false, Method(FletTypeFacts.Bool, Parameter("value")));
            module.NativeMethod(FletTypeFacts.Map, "remove", 1, 1,
                (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.True),
                false, false, Method(FletTypeFacts.Bool, Parameter("key")));
        }

        private static FletCallResult Ignore(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.Null);

        private static FletNativeMemberInterface Method(string returns, params FletNativeParameterInfo[] parameters) =>
            new("Not the standard member.", returns, parameters);

        private static FletNativeParameterInfo Parameter(string name) =>
            new(name, FletTypeFacts.Any, false, "A value.");
    }
}
