using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The compact ordered hash table behind Map and Set, held against the simplest correct model of an
/// insertion-ordered map (a Dictionary plus a key list, which is what Map used to be) under long random runs.
/// </summary>
public sealed class OrderedTableTests
{
    [Theory]
    [InlineData(1, 64)]
    [InlineData(2, 1_000)]
    [InlineData(3, 20_000)]
    public void Map_AgreesWithAnInsertionOrderedModelUnderRandomOperations(int seed, int keySpace)
    {
        Random random = new(seed);
        FletMap map = new(1, []);
        Dictionary<FletValue, FletValue> modelValues = [];
        List<FletValue> modelOrder = [];
        FletValue[] keys = Enumerable.Range(0, keySpace)
            .Select(index => index % 3 == 0
                ? FletValue.FromString($"key-{index}")
                : FletValue.FromInteger(index * 7919L - 40_000))
            .ToArray();

        for (int step = 0; step < 60_000; step++)
        {
            FletValue key = keys[random.Next(keys.Length)];
            int operation = random.Next(100);
            if (operation < 50)
            {
                FletValue value = FletValue.FromInteger(step);
                map.Set(key, value);
                if (!modelValues.ContainsKey(key))
                    modelOrder.Add(key);
                modelValues[key] = value;
            }
            else if (operation < 85)
            {
                bool removed = map.Remove(key);
                Assert.Equal(modelValues.Remove(key), removed);
                if (removed)
                    modelOrder.Remove(key);
            }
            else if (operation < 99)
            {
                Assert.Equal(modelValues.TryGetValue(key, out FletValue expected), map.TryGetValue(key, out FletValue actual));
                Assert.Equal(expected, actual);
            }
            else
            {
                AssertSameOrder(modelOrder, modelValues, map);
                if (random.Next(10) == 0)
                {
                    map.Clear();
                    modelValues.Clear();
                    modelOrder.Clear();
                }
            }

            Assert.Equal(modelValues.Count, map.Count);
            Assert.True(map.UsedSlots - map.Count <= map.Count + 1);
            Assert.True(map.Count <= map.IndexCapacity - map.IndexCapacity / 8 || map.IndexCapacity == 0);
        }

        AssertSameOrder(modelOrder, modelValues, map);
    }

    [Theory]
    [InlineData(4, 64, -1)]
    [InlineData(5, 3_000, -1)]
    [InlineData(6, 3_000, 30_000)]
    public void IntKeyedMap_AgreesWithTheModelInEitherForm(int seed, int keySpace, int stringKeyStep)
    {
        // Int keys only, so the table keeps its Int form, until a String key arrives at stringKeyStep and converts it.
        Random random = new(seed);
        FletMap map = new(1, []);
        Dictionary<FletValue, FletValue> modelValues = [];
        List<FletValue> modelOrder = [];
        long[] extremes = [long.MinValue, long.MaxValue, long.MinValue + 1, -1, 0, 1L << 53, (1L << 53) + 1];
        FletValue[] keys = Enumerable.Range(0, keySpace)
            .Select(index => FletValue.FromInteger(index < extremes.Length
                ? extremes[index]
                : (index * 2_654_435_761L) ^ -(index % 7)))
            .ToArray();

        for (int step = 0; step < 60_000; step++)
        {
            FletValue key = keys[random.Next(keys.Length)];
            if (step == stringKeyStep)
            {
                Assert.True(map.HoldsIntegerKeys);
                key = FletValue.FromString("late");
            }
            int operation = random.Next(100);
            if (operation < 50 || step == stringKeyStep)
            {
                FletValue value = FletValue.FromInteger(step);
                map.Set(key, value);
                if (!modelValues.ContainsKey(key))
                    modelOrder.Add(key);
                modelValues[key] = value;
            }
            else if (operation < 80)
            {
                bool removed = map.Remove(key);
                Assert.Equal(modelValues.Remove(key), removed);
                if (removed)
                    modelOrder.Remove(key);
            }
            else if (operation < 99)
            {
                // A Float equal to a small Int key finds it, as the model's FletValue equality does.
                long integer = key.AsInteger();
                FletValue probe = integer > -(1L << 53) && integer < 1L << 53 && random.Next(4) == 0
                    ? FletValue.FromFloat(integer)
                    : key;
                Assert.Equal(modelValues.TryGetValue(probe, out FletValue expected),
                    map.TryGetValue(probe, out FletValue actual));
                Assert.Equal(expected, actual);
                Assert.Equal(modelValues.ContainsKey(probe), map.ContainsKey(probe));
            }
            else
            {
                AssertSameOrder(modelOrder, modelValues, map);
                if (random.Next(10) == 0)
                {
                    map.Clear();
                    modelValues.Clear();
                    modelOrder.Clear();
                }
            }

            Assert.Equal(modelValues.Count, map.Count);
            Assert.Equal(stringKeyStep < 0 || step < stringKeyStep, map.HoldsIntegerKeys);
            Assert.True(map.UsedSlots - map.Count <= map.Count + 1);
            Assert.True(map.Count <= map.IndexCapacity - map.IndexCapacity / 8 || map.IndexCapacity == 0);
        }

        AssertSameOrder(modelOrder, modelValues, map);
    }

    [Fact]
    public void IntForm_AnswersEveryOtherKeyAsTheGeneralFormDoes()
    {
        FletSet set = new(1);
        foreach (long value in new[] { 3L, -7, 0, long.MinValue, long.MaxValue, 1L << 53 })
            Assert.True(set.Add(FletValue.FromInteger(value)));

        // Equal Floats are found, and never stored beside the Int; nothing else equals an Int.
        Assert.True(set.Contains(FletValue.FromFloat(3.0)));
        Assert.True(set.Contains(FletValue.FromFloat(-0.0)));
        Assert.True(set.Contains(FletValue.FromFloat(-7.0)));
        Assert.False(set.Contains(FletValue.FromFloat(3.5)));
        Assert.False(set.Contains(FletValue.FromFloat(double.NaN)));
        Assert.False(set.Contains(FletValue.FromFloat(double.PositiveInfinity)));
        Assert.False(set.Contains(FletValue.FromFloat(-1e300)));
        Assert.False(set.Contains(FletValue.FromString("3")));
        Assert.False(set.Contains(FletValue.Null));
        Assert.False(set.Contains(FletValue.True));
        Assert.True(set.HoldsIntegerKeys);
        Assert.True(set.Remove(FletValue.FromFloat(-7.0)));
        Assert.False(set.ContainsInteger(-7));
        Assert.False(set.Add(FletValue.FromFloat(3.0)));
        Assert.Equal(5, set.Count);

        // A Float that several Ints round to (2^53 + 1 rounds to 2^53) is looked up in the general form.
        Assert.True(set.Contains(FletValue.FromFloat(9007199254740992.0)));
        Assert.True(set.Contains(FletValue.FromFloat(9223372036854775808.0)));
        Assert.False(set.HoldsIntegerKeys);
        Assert.Equal(
            new[] { 3L, 0, long.MinValue, long.MaxValue, 1L << 53 },
            set.Values.Select(value => value.AsInteger()));
        Assert.True(set.ContainsInteger(long.MinValue));
        Assert.True(set.RemoveInteger(0));
        Assert.True(set.AddInteger(0));
        Assert.Equal(0, set.GetKeyAt(set.Count - 1).AsInteger());
    }

    [Fact]
    public void IntForm_RemovalAndReinsertionKeepInsertionOrderAndVersions()
    {
        FletMap map = new(1, []);
        for (long key = -50; key < 50; key++)
            map.SetInteger(key * 1_000_003, FletValue.FromInteger(key));
        int version = map.Version;

        Assert.True(map.RemoveInteger(-50 * 1_000_003L));
        Assert.Equal(++version, map.Version);
        Assert.False(map.RemoveInteger(12345));
        Assert.Equal(version, map.Version);
        map.SetInteger(-50 * 1_000_003L, FletValue.FromString("back"));
        Assert.Equal(++version, map.Version);
        map.SetInteger(0, FletValue.FromString("replaced"));
        Assert.Equal(++version, map.Version);

        Assert.Equal(-49 * 1_000_003L, map.GetKeyAt(0).AsInteger());
        Assert.Equal(-50 * 1_000_003L, map.GetKeyAt(map.Count - 1).AsInteger());
        Assert.Equal("back", map.GetValueAt(map.Count - 1).AsString());
        Assert.True(map.TryGetIntegerValue(0, out FletValue replaced));
        Assert.Equal("replaced", replaced.AsString());
        Assert.Equal(version, map.Version);
        Assert.Equal(100, map.Count);

        // Draining and refilling keeps the Int form, and the order is the new insertion order.
        for (long key = -50; key < 50; key++)
            Assert.True(map.RemoveInteger(key * 1_000_003));
        Assert.Equal(0, map.Count);
        Assert.Equal(0, map.UsedSlots);
        map.SetInteger(7, FletValue.Null);
        map.SetInteger(long.MinValue, FletValue.Null);
        Assert.True(map.HoldsIntegerKeys);
        Assert.Equal(new[] { 7L, long.MinValue }, map.Entries.Select(entry => entry.Key.AsInteger()));
    }

    [Fact]
    public void Set_FindsEqualMembersAcrossKindsAsMapKeysDo()
    {
        FletSet set = new(1);
        Assert.True(set.Add(FletValue.FromInteger(1)));
        Assert.False(set.Add(FletValue.FromFloat(1.0)));
        Assert.True(set.Add(FletValue.FromString("1")));
        Assert.True(set.Contains(FletValue.FromFloat(1.0)));
        Assert.True(set.Add(FletValue.Null));
        Assert.False(set.Add(FletValue.Null));
        Assert.Equal(3, set.Count);
    }

    [Fact]
    public void GroupMatching_VectorizedAndScalarAgree()
    {
        Random random = new(7);
        byte[] control = new byte[64];
        byte[] interesting = [0x80, 0xFE, 0x00, 0x01, 0x7F, 0x2A];
        for (int round = 0; round < 2_000; round++)
        {
            for (int index = 0; index < control.Length; index++)
            {
                control[index] = random.Next(2) == 0
                    ? interesting[random.Next(interesting.Length)]
                    : (byte)random.Next(256);
            }
            int start = random.Next(control.Length / 16) * 16;
            byte tag = interesting[random.Next(interesting.Length)];

            uint scalar = FletOrderedTable<FletValue>.MatchByteScalar(control, start, tag);
            Assert.Equal(scalar, FletOrderedTable<FletValue>.MatchByteVectorized(control, start, tag));
            Assert.Equal(scalar, FletOrderedTable<FletValue>.MatchByte(control, start, tag));

            uint free = 0;
            for (int offset = 0; offset < 16; offset++)
            {
                if (control[start + offset] >= 0x80)
                    free |= 1u << offset;
            }
            Assert.Equal(free, FletOrderedTable<FletValue>.MatchFree(control, start));
        }
    }

    [Fact]
    public void Churn_AtASteadySize_NeverGrowsTheIndex()
    {
        // The worst shape for a probing table: a size held near the load bound while keys come and go, which
        // fills the index with deleted slots. Rebuilding in place reclaims them; the index must not keep growing.
        FletMap map = new(1, []);
        for (int key = 0; key < 1_500; key++)
            map.Set(FletValue.FromInteger(key), FletValue.Null);
        int capacity = map.IndexCapacity;

        for (int key = 1_500; key < 200_000; key++)
        {
            map.Remove(FletValue.FromInteger(key - 1_500));
            map.Set(FletValue.FromInteger(key), FletValue.Null);
        }

        Assert.Equal(1_500, map.Count);
        Assert.Equal(capacity, map.IndexCapacity);
        Assert.Equal(198_500, map.GetKeyAt(0).AsInteger());
        Assert.Equal(199_999, map.GetKeyAt(map.Count - 1).AsInteger());
    }

    private static void AssertSameOrder(
        List<FletValue> modelOrder,
        Dictionary<FletValue, FletValue> modelValues,
        FletMap map)
    {
        Assert.Equal(modelOrder, map.Entries.Select(entry => entry.Key));
        Assert.Equal(modelOrder.Select(key => modelValues[key]), map.Entries.Select(entry => entry.Value));
        for (int index = 0; index < map.Count; index++)
            Assert.Equal(modelOrder[index], map.GetKeyAt(index));
    }
}
