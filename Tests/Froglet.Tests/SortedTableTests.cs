using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The B+tree behind SortedMap and SortedSet, held against SortedDictionary under long random runs at several node
/// widths, with every structural invariant checked as it goes.
/// </summary>
public sealed class SortedTableTests
{
    [Theory]
    [InlineData(4, 1, 200)]
    [InlineData(4, 2, 5_000)]
    [InlineData(8, 3, 2_000)]
    [InlineData(32, 4, 20_000)]
    [InlineData(64, 5, 50_000)]
    public void Map_AgreesWithSortedDictionaryUnderRandomOperations(int order, int seed, int keySpace)
    {
        Random random = new(seed);
        FletSortedMap map = new(1, order);
        SortedDictionary<long, long> model = [];

        for (int step = 0; step < 40_000; step++)
        {
            long key = random.Next(keySpace) - keySpace / 3;
            int operation = random.Next(100);
            if (operation < 55)
            {
                map.Set(FletValue.FromInteger(key), FletValue.FromInteger(step));
                model[key] = step;
            }
            else if (operation < 95)
            {
                Assert.Equal(model.Remove(key), map.Remove(FletValue.FromInteger(key)));
            }
            else if (operation < 99)
            {
                Assert.Equal(model.TryGetValue(key, out long expected), map.TryGetValue(FletValue.FromInteger(key),
                    out FletValue actual));
                if (model.ContainsKey(key))
                    Assert.Equal(expected, actual.AsInteger());
            }
            else
            {
                map.Validate();
                long[] keys = [.. model.Keys];
                Assert.Equal(keys, map.Entries.Select(entry => entry.Key.AsInteger()));
                for (int index = 0; index < keys.Length; index++)
                    Assert.Equal(keys[index], map.GetKeyAt(index).AsInteger());
            }
            Assert.Equal(model.Count, map.Count);
        }

        map.Validate();
        Assert.Equal(model.Keys, map.Entries.Select(entry => entry.Key.AsInteger()));
        Assert.Equal(model.Values, map.Entries.Select(entry => entry.Value.AsInteger()));
    }

    [Fact]
    public void Map_DrainsToEmptyAndShrinksItsHeight()
    {
        FletSortedMap map = new(1, 4);
        for (int key = 0; key < 3_000; key++)
            map.Set(FletValue.FromInteger(key), FletValue.Null);
        int tall = map.Height;
        Assert.True(tall >= 5);
        for (int key = 0; key < 3_000; key += 2)
            map.Remove(FletValue.FromInteger(key));
        map.Validate();
        for (int key = 2_999; key >= 0; key -= 2)
            map.Remove(FletValue.FromInteger(key));
        map.Validate();
        Assert.Equal(0, map.Count);
        Assert.Equal(1, map.Height);
        map.Set(FletValue.FromInteger(7), FletValue.Null);
        Assert.Equal(7, map.First.AsInteger());
    }

    [Fact]
    public void RangeQueries_FindFloorsCeilingsAndHalfOpenRanges()
    {
        FletSortedSet set = new(1, 4);
        for (int value = 0; value < 1_000; value += 10)
            set.Add(FletValue.FromInteger(value));

        Assert.True(set.TryFloor(FletValue.FromInteger(55), out FletValue floor));
        Assert.True(set.TryCeiling(FletValue.FromInteger(55), out FletValue ceiling));
        Assert.Equal((50L, 60L), (floor.AsInteger(), ceiling.AsInteger()));
        Assert.True(set.TryFloor(FletValue.FromInteger(60), out floor));
        Assert.Equal(60, floor.AsInteger());
        Assert.False(set.TryFloor(FletValue.FromInteger(-1), out _));
        Assert.False(set.TryCeiling(FletValue.FromInteger(991), out _));
        Assert.True(set.TryCeiling(FletValue.FromFloat(989.5), out ceiling));
        Assert.Equal(990, ceiling.AsInteger());

        Assert.Equal([200L, 210, 220], set.Range(FletValue.FromInteger(195), FletValue.FromInteger(230))
            .Select(value => value.AsInteger()));
        Assert.Empty(set.Range(FletValue.FromInteger(5), FletValue.FromInteger(10)));
        Assert.Equal(100, set.Range(FletValue.FromInteger(-50), FletValue.FromInteger(5_000)).Count);
    }

    [Fact]
    public void KeyOrder_IsExactBetweenIntsAndFloatsAndOrdinalForStrings()
    {
        long big = (1L << 53) + 1;
        Assert.True(FletKeyOrder.Compare(FletValue.FromInteger(big), FletValue.FromFloat(1L << 53)) > 0);
        Assert.Equal(0, FletKeyOrder.Compare(FletValue.FromInteger(3), FletValue.FromFloat(3.0)));
        Assert.True(FletKeyOrder.Compare(FletValue.FromInteger(3), FletValue.FromFloat(3.5)) < 0);
        Assert.True(FletKeyOrder.Compare(FletValue.FromInteger(-3), FletValue.FromFloat(-3.5)) > 0);
        Assert.True(FletKeyOrder.Compare(FletValue.FromInteger(long.MaxValue), FletValue.FromFloat(1e19)) < 0);
        Assert.True(FletKeyOrder.Compare(FletValue.FromString("B"), FletValue.FromString("a")) < 0);
        Assert.False(FletKeyOrder.IsOrderable(FletValue.FromFloat(double.NaN)));
        Assert.False(FletKeyOrder.IsOrderable(FletValue.True));

        FletSortedSet set = new(1);
        Assert.True(set.TryAccept(FletValue.FromString("x")));
        set.Add(FletValue.FromInteger(1));
        Assert.False(set.TryAccept(FletValue.FromString("x")));
        Assert.True(set.TryAccept(FletValue.FromFloat(2.5)));
        Assert.False(set.Add(FletValue.FromFloat(1.0)));
    }

    [Fact]
    public void SequentialReadsByPosition_AdvanceWithoutAllocating()
    {
        FletSortedSet set = new(1);
        for (int value = 0; value < 10_000; value++)
            set.Add(FletValue.FromInteger(value * 3));
        long Sum()
        {
            long total = 0;
            for (int index = 0; index < set.Count; index++)
                total += set.GetKeyAt(index).AsInteger();
            return total;
        }

        Assert.Equal(3L * 9_999 * 10_000 / 2, Sum());
        Assert.Equal(0, CollectionTypeTests.MeasureAllocatedBytes(() => Sum()));
    }
}
