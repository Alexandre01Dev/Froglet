using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Runtime;
using Xunit;
using static Froglet.Tests.CollectionTypeTests;

namespace Froglet.Tests;

/// <summary>
/// <c>PersistentList&lt;T&gt;</c> and <c>PersistentMap&lt;K, V&gt;</c>: the structures held against simple models
/// with every old version kept and re-checked (persistence is the property, not just the final state), their
/// value semantics, and the language surface on both backends.
/// </summary>
public sealed class PersistentCollectionTests
{
    // ---------------------------------------------------------------------------------------------------
    // The vector trie
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void List_KeepsEveryOldVersionIntactAcrossTrieLevels()
    {
        Random random = new(11);
        FletPersistentList list = FletPersistentList.Empty;
        List<long> model = [];
        List<(FletPersistentList Version, long[] Expected)> snapshots = [];

        // Grows past 32 (the tail), 1 024 (a second level) and 32 768 (a third), shrinks back, and edits on the way.
        for (int step = 0; step < 80_000; step++)
        {
            int operation = random.Next(100);
            if (operation < 60 || model.Count == 0 || step < 40_000 && operation < 85)
            {
                list = list.Add(FletValue.FromInteger(step));
                model.Add(step);
            }
            else if (operation < 85)
            {
                list = list.RemoveLast();
                model.RemoveAt(model.Count - 1);
            }
            else
            {
                int index = random.Next(model.Count);
                list = list.Set(index, FletValue.FromInteger(-step));
                model[index] = -step;
            }

            if (step % 4_000 == 0 || model.Count is 32 or 33 or 1_024 or 1_025 or 1_056 or 32_768)
                snapshots.Add((list, [.. model]));
        }

        snapshots.Add((list, [.. model]));
        foreach ((FletPersistentList version, long[] expected) in snapshots)
        {
            Assert.Equal(expected.Length, version.Count);
            Assert.Equal(expected, version.Select(value => value.AsInteger()));
            for (int index = 0; index < expected.Length; index += 97)
                Assert.Equal(expected[index], version[index].AsInteger());
        }
    }

    [Fact]
    public void List_MixingIntsAndOtherValues_KeepsEveryVersionAndEqualsItsBulkCopy()
    {
        // Leaves hold longs while all their elements are Ints: a String, a Float or null set or added into one
        // copies it into values, and the older versions keep their Int leaves.
        Random random = new(12);
        FletPersistentList list = FletPersistentList.Empty;
        List<FletValue> model = [];
        List<(FletPersistentList Version, FletValue[] Expected)> snapshots = [];
        for (int step = 0; step < 20_000; step++)
        {
            int kind = random.Next(40);
            FletValue value = kind switch
            {
                0 => FletValue.FromString($"s{step}"),
                1 => FletValue.FromFloat(step + 0.5),
                2 => FletValue.Null,
                3 => FletValue.FromFloat(step),
                _ => FletValue.FromInteger(step % 2 == 0 ? step : -(long)step * 1_000_000_007)
            };
            int operation = random.Next(100);
            if (operation < 55 || model.Count == 0)
            {
                list = list.Add(value);
                model.Add(value);
            }
            else if (operation < 70)
            {
                list = list.RemoveLast();
                model.RemoveAt(model.Count - 1);
            }
            else
            {
                int index = random.Next(model.Count);
                list = list.Set(index, value);
                model[index] = value;
            }

            if (step % 1_000 == 0 || model.Count is 32 or 33 or 1_024 or 1_025)
                snapshots.Add((list, [.. model]));
        }

        snapshots.Add((list, [.. model]));
        foreach ((FletPersistentList version, FletValue[] expected) in snapshots)
        {
            Assert.Equal(expected, version);
            for (int index = 0; index < expected.Length; index++)
            {
                Assert.Equal(expected[index].Kind, version[index].Kind);
                Assert.Equal(expected[index], version.GetUnchecked(index));
                bool integer = version.TryGetIntegerUnchecked(index, out long read);
                Assert.Equal(expected[index].Kind == FletValueKind.Integer, integer);
                if (integer)
                    Assert.Equal(expected[index].AsInteger(), read);
            }
            FletPersistentList bulk = FletPersistentList.Create(expected);
            Assert.Equal(FletValue.FromPersistentList(bulk), FletValue.FromPersistentList(version));
            Assert.Equal(FletValue.FromPersistentList(bulk).GetHashCode(),
                FletValue.FromPersistentList(version).GetHashCode());
        }
    }

    [Fact]
    public void List_BuiltInBulkEqualsTheListBuiltByAppending()
    {
        foreach (int size in new[] { 0, 1, 31, 32, 33, 64, 65, 1_023, 1_024, 1_025, 1_056, 1_057, 33_000 })
        {
            FletValue[] values = Enumerable.Range(0, size).Select(index => FletValue.FromInteger(index)).ToArray();
            FletPersistentList bulk = FletPersistentList.Create(values);
            FletPersistentList appended = FletPersistentList.Empty;
            foreach (FletValue value in values)
                appended = appended.Add(value);

            Assert.Equal(size, bulk.Count);
            Assert.Equal(appended.Select(value => value.AsInteger()), bulk.Select(value => value.AsInteger()));
            Assert.Equal(FletValue.FromPersistentList(appended), FletValue.FromPersistentList(bulk));
            Assert.Equal(FletValue.FromPersistentList(appended).GetHashCode(),
                FletValue.FromPersistentList(bulk).GetHashCode());
            if (size > 0)
            {
                // The bulk list must also grow and shrink like any other.
                FletPersistentList grown = bulk.Add(FletValue.FromInteger(size)).RemoveLast().RemoveLast();
                Assert.Equal(size - 1, grown.Count);
                Assert.Equal(Enumerable.Range(0, size - 1).Select(index => (long)index),
                    grown.Select(value => value.AsInteger()));
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------
    // The CHAMP map
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Map_KeepsEveryOldVersionIntactUnderRandomOperations()
    {
        Random random = new(5);
        FletPersistentMap map = FletPersistentMap.Empty;
        Dictionary<FletValue, FletValue> model = [];
        List<(FletPersistentMap Version, Dictionary<FletValue, FletValue> Expected)> snapshots = [];
        FletValue[] keys = Enumerable.Range(0, 3_000)
            .Select(index => index % 2 == 0 ? FletValue.FromInteger(index) : FletValue.FromString($"k{index}"))
            .ToArray();

        for (int step = 0; step < 40_000; step++)
        {
            FletValue key = keys[random.Next(keys.Length)];
            if (random.Next(100) < 60)
            {
                FletValue value = FletValue.FromInteger(step);
                map = map.Set(key, value);
                model[key] = value;
            }
            else
            {
                FletPersistentMap removed = map.Remove(key);
                Assert.Equal(model.Remove(key), !ReferenceEquals(removed, map));
                map = removed;
            }
            Assert.Equal(model.Count, map.Count);
            if (step % 2_500 == 0)
                snapshots.Add((map, new Dictionary<FletValue, FletValue>(model)));
        }

        snapshots.Add((map, new Dictionary<FletValue, FletValue>(model)));
        foreach ((FletPersistentMap version, Dictionary<FletValue, FletValue> expected) in snapshots)
        {
            Assert.Equal(expected.Count, version.Count);
            foreach ((FletValue key, FletValue value) in expected)
            {
                Assert.True(version.TryGetValue(key, out FletValue actual));
                Assert.Equal(value, actual);
            }
            Assert.Equal(expected.Count, version.Entries.Count());
            Assert.Equal(expected.Keys.ToHashSet(), version.Entries.Select(entry => entry.Key).ToHashSet());
        }
    }

    [Fact]
    public void Map_IsCanonical_TheSameEntriesHaveTheSameOrderWhateverBuiltThem()
    {
        FletValue[] keys = Enumerable.Range(0, 2_000).Select(index => FletValue.FromString($"entity-{index}")).ToArray();
        FletPersistentMap forward = FletPersistentMap.Empty;
        foreach (FletValue key in keys)
            forward = forward.Set(key, key);

        FletPersistentMap scrambled = FletPersistentMap.Empty;
        foreach (FletValue key in keys.Reverse().Concat(keys.Take(700)))
            scrambled = scrambled.Set(key, FletValue.Null);
        foreach (FletValue key in keys.Take(500))
            scrambled = scrambled.Remove(key);
        foreach (FletValue key in keys)
            scrambled = scrambled.Set(key, key);

        Assert.Equal(forward.Entries.Select(entry => entry.Key), scrambled.Entries.Select(entry => entry.Key));
        Assert.Equal(FletValue.FromPersistentMap(forward), FletValue.FromPersistentMap(scrambled));
        Assert.Equal(FletValue.FromPersistentMap(forward).GetHashCode(),
            FletValue.FromPersistentMap(scrambled).GetHashCode());
    }

    [Fact]
    public void Map_KeepsKeysWhoseWholeHashCollides()
    {
        // Strings whose 32-bit hash collides exist by the birthday bound; find two, so the collision list below the
        // last trie level is exercised for real.
        Dictionary<int, string> seen = [];
        (string First, string Second)? pair = null;
        for (int index = 0; pair is null; index++)
        {
            string candidate = $"c{index}";
            int hash = FletValue.FromString(candidate).GetHashCode();
            if (seen.TryGetValue(hash, out string? earlier))
                pair = (earlier, candidate);
            else
                seen[hash] = candidate;
        }

        FletValue first = FletValue.FromString(pair.Value.First);
        FletValue second = FletValue.FromString(pair.Value.Second);
        FletPersistentMap map = FletPersistentMap.Empty.Set(first, FletValue.FromInteger(1)).Set(second,
            FletValue.FromInteger(2)).Set(FletValue.FromString("other"), FletValue.FromInteger(3));

        Assert.Equal(3, map.Count);
        Assert.True(map.TryGetValue(first, out FletValue one));
        Assert.True(map.TryGetValue(second, out FletValue two));
        Assert.Equal((1L, 2L), (one.AsInteger(), two.AsInteger()));

        FletPersistentMap withoutFirst = map.Remove(first);
        Assert.False(withoutFirst.ContainsKey(first));
        Assert.True(withoutFirst.TryGetValue(second, out two));
        Assert.Equal(2, two.AsInteger());
        Assert.Equal(FletValue.FromPersistentMap(FletPersistentMap.Empty.Set(second, FletValue.FromInteger(2))
                .Set(FletValue.FromString("other"), FletValue.FromInteger(3))),
            FletValue.FromPersistentMap(withoutFirst));
    }

    [Fact]
    public void ValueHashes_AreTheSameInEveryProcess()
    {
        // Pinned constants: a hash-ordered PersistentMap iterates in the same order on every run only if a value's
        // hash does not depend on the process. These fail if hashing ever goes back to .NET's seeded HashCode.
        Assert.Equal(FletHashing.String("frog"), FletValue.FromString("frog").GetHashCode());
        Assert.Equal(1_121_443_096, FletHashing.String("frog"));
        Assert.Equal(1_072_693_248, FletValue.FromInteger(1).GetHashCode());
        Assert.Equal(FletHashing.Combine(FletHashing.Seed(FletValueKind.Bool), 1), FletValue.True.GetHashCode());
    }

    // ---------------------------------------------------------------------------------------------------
    // The language surface
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void PersistentList_UpdatesReturnNewValuesOnBothBackends()
    {
        AssertSameOnVmAndIl("""
            PersistentList<Int> empty = PersistentList<Int>();
            var three = empty.add(1).add(2).add(3);
            var changed = three.set(-1, 30);
            print(empty, three, changed, changed.removeLast(), three.last, three[1], three.length);
            print(three == PersistentList<Int>([1, 2, 3]), three == changed, three.contains(2));
            PersistentList<Int> big = PersistentList<Int>();
            for (i in 0..3000) {
                big = big.add(i * 2);
            }
            var total = 0;
            for (value in big) {
                total = total + value;
            }
            var shrunk = big;
            for (i in 0..2990) {
                shrunk = shrunk.removeLast();
            }
            print(big.length, total, big[2048], shrunk, big.set(1500, -1)[1500], big[1500]);
            """,
            "PersistentList[] PersistentList[1, 2, 3] PersistentList[1, 2, 30] PersistentList[1, 2] 3 2 3\n" +
            "true false true\n" +
            "3000 8997000 4096 PersistentList[0, 2, 4, 6, 8, 10, 12, 14, 16, 18] -1 3000\n");
    }

    [Fact]
    public void PersistentMap_UpdatesReturnNewValuesOnBothBackends()
    {
        AssertSameOnVmAndIl("""
            PersistentMap<String, Int> empty = PersistentMap<String, Int>();
            var one = empty.set("frog", 1);
            var two = one.set("toad", 2);
            print(empty.length, one.length, two.length, two["toad"], two.get("newt", 9), two.containsKey("frog"));
            var removed = two.remove("frog");
            print(removed, two.containsKey("frog"), removed.containsKey("frog"));
            var built = PersistentMap<String, Int>({toad: 2, frog: 1});
            print(built == two, built.set("frog", 1) == built);
            var count = 0;
            for (key in two) {
                count = count + two[key];
            }
            print(count);
            print(two["missing"]);
            """, null, "FLET2502");
    }

    [Fact]
    public void PersistentCollections_AreValuesInsideRecords()
    {
        AssertSameOnVmAndIl("""
            record Inventory { items: PersistentList<String>, counts: PersistentMap<String, Int> }
            var left = Inventory(items: PersistentList<String>(["key"]), counts: PersistentMap<String, Int>({key: 1}));
            var right = Inventory(items: PersistentList<String>().add("key"), counts: PersistentMap<String, Int>().set("key", 1));
            var other = left with { items: left.items.add("coin") };
            print(left == right, left == other, left.items, other.items);
            Map<Inventory, String> names = {};
            names[left] = "first";
            print(names[right]);
            """, "true false PersistentList[key] PersistentList[key, coin]\nfirst\n");
    }

    [Fact]
    public void PersistentCollections_AreImmutableToTheChecker()
    {
        FletCompilationResult compilation = Compile("""
            PersistentList<Int> list = PersistentList<Int>([1, 2]);
            PersistentMap<String, Int> map = PersistentMap<String, Int>();
            list[0] = 5;
            list[0] += 1;
            map["frog"] = 1;
            list.add(3);
            map.set("toad", 2);
            list = list.add(3);
            map = map.remove("toad");
            """);

        Assert.Equal(5, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1259"));
        Assert.Contains(compilation.Diagnostics, diagnostic =>
            diagnostic.Message.Contains("list = list.set(index, value)", StringComparison.Ordinal));
    }

    [Fact]
    public void PersistentCollections_AreCovariantOnlyWhereNothingConverts()
    {
        FletCompilationResult compilation = Compile("""
            PersistentList<Int> integers = PersistentList<Int>([1, 2]);
            PersistentList<Number> numbers = integers;
            PersistentList<Any> anything = integers;
            PersistentList<Float> floats = integers;
            List<Int> mutable = integers;
            PersistentMap<String, Int> scores = PersistentMap<String, Int>();
            PersistentMap<String, Number> wider = scores;
            PersistentMap<Any, Int> widerKeys = scores;
            Set<Int> source = Set<Int>();
            var fromSet = PersistentList<Int>(source);
            var wrongElements = PersistentList<String>(integers);
            var notACollection = PersistentList<Int>(42);
            var fromMap = PersistentMap<String, Int>({frog: 1});
            var wrongKeys = PersistentMap<Int, Int>({frog: 1});
            integers.add("wrong");
            scores.set(1, 2);
            """);

        string[] codes = [.. compilation.Diagnostics.Select(diagnostic => diagnostic.Code)];
        // Float elements, a mutable List, wider keys, a source that is no collection, a source with other keys, and the
        // Int key given to set: six FLET1215. The String source and the String added are FLET1226.
        Assert.Equal(6, codes.Count(code => code == "FLET1215"));
        Assert.Equal(2, codes.Count(code => code == "FLET1226"));
        Assert.Equal(2, codes.Count(code => code == "FLET1259"));
    }

    [Fact]
    public void PersistentCollections_FollowTheRealTimeRules()
    {
        FletCompilationResult updates = CompileWithGame("""
            var list = PersistentList<Int>([1]);
            var map = PersistentMap<String, Int>({a: 1});
            on game.update(dt) {
                list = list.add(2);
                map = map.set("b", 2);
                var built = PersistentList<Int>();
            }
            """);
        Assert.Equal(3, updates.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET5004"));

        FletCompilationResult reads = CompileWithGame("""
            var list = PersistentList<Int>([1]);
            var map = PersistentMap<String, Int>({a: 1});
            on game.update(dt) {
                PersistentList<Int> empty;
                var total = list[0] + list.last + list.length + map["a"] + map.length;
                if (map.containsKey("a")) {
                    for (value in list) {
                        total = total + value;
                    }
                }
            }
            """);
        Assert.True(reads.IsSuccess, FormatDiagnostics(reads));
    }

    [Fact]
    public void NativeCBackend_EmitsThePersistentCollectionsAndRefusesOtherKeys()
    {
        // Native since the C backend's trie and CHAMP: a PersistentMap's iteration order is its hash order, which the
        // native runtime reproduces for Int and String keys only, so any other key is refused.
        // CBackendTests.Collections compares the native answers, and refuses a persistent type that can be cyclic.
        (string Kernel, bool Native)[] kernels =
        [
            ("fun kernel(n: Int): Int { var list = PersistentList<Int>().add(n); return list.length; }", true),
            ("fun kernel(n: Int): Int { var map = PersistentMap<Int, Int>().set(n, n); return map.length; }", true),
            ("fun kernel(n: Int): Int { var map = PersistentMap<Float, Int>().set(1.5, n); return map.length; }", false)
        ];
        foreach ((string kernel, bool native) in kernels)
        {
            FletCompilationResult compilation = FletCompilation
                .Create($"{kernel}\nvar unused = kernel(1);", "backend.flet")
                .Compile(CreateHost(TextWriter.Null));
            Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
            FletCCompilationResult emitted = new FletCCompiler(compilation.Module!).CompileFunction("kernel");
            Assert.True(emitted.IsSuccess == native, $"{kernel}: {emitted.FailureReason}");
            if (!native)
                Assert.StartsWith("FLETC15", emitted.FailureReason!.Code);
        }
    }
}
