using Froglet.Hosting;

namespace Froglet.Runtime;

/// <summary>
/// <c>List.sort()</c> and <c>List.sort(compare)</c> (FROGLET_SPEC.md §5, Lists): a stable sort in place, ascending.
/// </summary>
/// <remarks>
/// <para>
/// Without a comparator the values are ordered as sorted-collection keys are (<see cref="FletKeyOrder"/>): numbers
/// among themselves, exactly (an Int and a Float by value), or Strings among themselves, ordinally — by UTF-16 code
/// unit, as string equality and <c>SortedSet&lt;String&gt;</c> compare. Anything else, a NaN, or numbers mixed with
/// Strings is <c>FLET2508</c>, and the List is left as it was. A comparator <c>fun(a, b): Int</c> answers negative
/// when <c>a</c> goes first, positive when <c>b</c> does, and zero when they tie.
/// </para>
/// <para>
/// The algorithm is fixed, so that every backend calls a comparator with the same pairs in the same order and a
/// comparator with side effects prints the same thing everywhere (the C runtime's <c>froglet_list_sort</c> and the
/// web runtime's <c>$lo</c> are this same loop): a bottom-up merge sort, runs of width 1, 2, 4… merged from left to
/// right, each merge calling <c>compare(left, right)</c> and taking the left value unless the answer is positive, which
/// is what makes it stable. It sorts a copy and writes it back once, so a comparator that fails leaves the List as it
/// was; one that changes the List it is sorting fails at once with <c>FLET2504</c>, the code iteration gives.
/// </para>
/// </remarks>
internal static class FletListSort
{
    /// <summary>Sorts <paramref name="list"/>; a comparator is called through the runtime that runs the program.</summary>
    public static FletCallResult Sort(IFletObjectRuntime? runtime, FletList list, FletValue? comparator)
    {
        int count = list.Count;
        if (comparator is not { } compare)
        {
            if (list.HoldsIntegers)
            {
                list.SortIntegers();
                return FletCallResult.Success(FletValue.Null);
            }
            FletValue[] values = Snapshot(list);
            if (!TryCheckOrderable(values, out FletCallResult refusal))
                return refusal;
            MergeSort(values, static (left, right) => FletKeyOrder.Compare(left, right));
            list.StoreSorted(values);
            return FletCallResult.Success(FletValue.Null);
        }

        if (compare.Kind != FletValueKind.Function || runtime is null)
        {
            return FletCallResult.Failure("FLET2028",
                $"sort expects a function fun(a, b): Int as its comparator, but received '{FletTypeFacts.GetTypeName(compare)}'.");
        }
        // The arity is checked before anything is compared, as natively, so a List of fewer than two values refuses a
        // comparator of the wrong shape too.
        if (compare.AsClosure().Function.ParameterCount != 2)
        {
            return FletCallResult.Failure("FLET2029",
                $"Function expects {compare.AsClosure().Function.ParameterCount} argument(s), but received 2.");
        }
        int version = list.Version;
        FletValue[] items = Snapshot(list);
        FletValue[] pair = new FletValue[2];
        try
        {
            MergeSort(items, (left, right) =>
            {
                pair[0] = left;
                pair[1] = right;
                FletValue answer = runtime.CallFunction(compare, pair);
                if (list.Version != version)
                    throw new SortFailure("FLET2504", "The List changed while sort was ordering it.");
                return answer.Kind == FletValueKind.Integer
                    ? answer.AsInteger().CompareTo(0L)
                    : throw new SortFailure("FLET3002",
                        $"A sort comparator returns an Int, but this one returned '{FletTypeFacts.GetTypeName(answer)}'.");
            });
        }
        catch (SortFailure failure)
        {
            return FletCallResult.Failure(failure.Code, failure.Message);
        }
        list.StoreSorted(items);
        return FletCallResult.Success(FletValue.Null);
    }

    private static FletValue[] Snapshot(FletList list)
    {
        FletValue[] values = new FletValue[list.Count];
        for (int index = 0; index < values.Length; index++)
            values[index] = list.GetUnchecked(index);
        return values;
    }

    /// <summary>FLET2508 unless every value is an orderable key of one family, all numbers or all Strings.</summary>
    private static bool TryCheckOrderable(FletValue[] values, out FletCallResult refusal)
    {
        refusal = default;
        for (int index = 0; index < values.Length; index++)
        {
            FletValue value = values[index];
            if (FletKeyOrder.IsOrderable(value) && FletKeyOrder.AreComparable(value, values[0]))
                continue;
            refusal = FletCallResult.Failure("FLET2508",
                "sort() orders numbers or Strings, one kind per List, and cannot order " +
                $"'{FletTypeFacts.GetTypeName(value)}' {value.ToDisplayString()} here; give sort a comparator.");
            return false;
        }
        return true;
    }

    /// <summary>
    /// The bottom-up merge sort every backend runs (see the remarks): stable, n log n comparisons at most, one
    /// scratch array.
    /// </summary>
    internal static void MergeSort(FletValue[] items, Func<FletValue, FletValue, int> compare)
    {
        int count = items.Length;
        if (count < 2)
            return;
        FletValue[] source = items;
        FletValue[] target = new FletValue[count];
        for (long width = 1; width < count; width *= 2)
        {
            for (long start = 0; start < count; start += 2 * width)
            {
                int low = (int)start;
                int middle = (int)Math.Min(start + width, count);
                int high = (int)Math.Min(start + 2 * width, count);
                int left = low;
                int right = middle;
                int next = low;
                while (left < middle && right < high)
                    target[next++] = compare(source[left], source[right]) <= 0 ? source[left++] : source[right++];
                while (left < middle)
                    target[next++] = source[left++];
                while (right < high)
                    target[next++] = source[right++];
            }
            (source, target) = (target, source);
        }
        if (!ReferenceEquals(source, items))
            Array.Copy(source, items, count);
    }

    private sealed class SortFailure(string code, string message) : Exception(message)
    {
        public string Code { get; } = code;
    }
}
