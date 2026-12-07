namespace Froglet.Runtime;

/// <summary>
/// The total order of sorted-collection keys: numbers among themselves, exactly, or Strings among themselves,
/// ordinally. Nothing else is a sorted key, and the two families never mix in one collection.
/// </summary>
internal static class FletKeyOrder
{
    /// <summary>Whether a value can be a sorted key at all: an Int, a Float other than NaN, or a String.</summary>
    public static bool IsOrderable(FletValue value) => value.Kind switch
    {
        FletValueKind.Integer or FletValueKind.String => true,
        FletValueKind.Float => !double.IsNaN(value.AsFloat()),
        _ => false
    };

    /// <summary>Whether two orderable keys belong to the same family, numbers or Strings.</summary>
    public static bool AreComparable(FletValue left, FletValue right) =>
        (left.Kind == FletValueKind.String) == (right.Kind == FletValueKind.String);

    /// <summary>
    /// Compares two keys of one family. Two Ints compare as integers and two Floats as doubles; an Int and a Float
    /// compare exactly, so 2^53 + 1 stays above 2^53.0 where a conversion to double would call them equal. Strings
    /// compare ordinally, as Froglet string equality does.
    /// </summary>
    public static int Compare(FletValue left, FletValue right)
    {
        if (left.Kind == FletValueKind.String)
            return string.CompareOrdinal(left.AsString(), right.AsString());
        if (left.Kind == FletValueKind.Integer && right.Kind == FletValueKind.Integer)
            return left.AsInteger().CompareTo(right.AsInteger());
        if (left.Kind == FletValueKind.Float && right.Kind == FletValueKind.Float)
            return left.AsFloat().CompareTo(right.AsFloat());
        return left.Kind == FletValueKind.Integer
            ? CompareIntegerToFloat(left.AsInteger(), right.AsFloat())
            : -CompareIntegerToFloat(right.AsInteger(), left.AsFloat());
    }

    private static int CompareIntegerToFloat(long integer, double value)
    {
        // Every long is below 2^63 and at or above -2^63, both exactly representable as doubles.
        if (value >= 9.2233720368547758E18)
            return -1;
        if (value < -9.2233720368547758E18)
            return 1;
        long truncated = (long)value;
        if (integer != truncated)
            return integer < truncated ? -1 : 1;
        double fraction = value - truncated;
        return fraction > 0 ? -1 : fraction < 0 ? 1 : 0;
    }
}

/// <summary>
/// The in-memory B+tree behind <see cref="FletSortedMap"/> and <see cref="FletSortedSet"/>.
/// </summary>
/// <remarks>
/// <para>
/// Every entry lives in a leaf; branches hold only separator keys, child pointers and each child's entry count.
/// A node holds up to <see cref="Order"/> keys (children, for a branch) in one contiguous array, so a lookup is a
/// binary search inside a few cache lines per level rather than one pointer chase per comparison, which is what a
/// red-black tree costs. The width was chosen by measurement (Tools/FrogletBenchmarks, <c>structures</c>).
/// </para>
/// <para>
/// Lookup, insertion and removal are O(log n): O(log_b n) nodes, a binary search in each. Insertion splits a full
/// node; removal borrows from a sibling or merges with one, so every node but the root stays at least half full.
/// Leaves are linked, so in-order iteration costs O(1) per key, and the entry counts make the key at a position
/// O(log n) to find. Iteration reads keys by position, sequentially, through a cursor that advances along the
/// leaves; any mutation moves <see cref="Version"/>, which also invalidates the cursor.
/// </para>
/// </remarks>
internal abstract class FletSortedTable<TPayload>
{
    /// <summary>
    /// The node width this runtime uses: the most keys a leaf, or children a branch, can hold. Measured at 100 000
    /// keys against widths 16, 32 and 128 and against a red-black tree (Tools/FrogletBenchmarks/README.md): 64 had
    /// the fastest lookups and iteration and the fewest bytes per entry, and 128 started to lose on removal.
    /// </summary>
    public const int DefaultOrder = 64;

    private Node _root;
    private Leaf _first;
    private Leaf _last;

    // The sequential cursor: the position, leaf and slot of the last key read by position, at this version.
    private int _cursorIndex = -1;
    private Leaf? _cursorLeaf;
    private int _cursorSlot;
    private int _cursorVersion = -1;

    private protected FletSortedTable(long identity, int order = DefaultOrder)
    {
        if (order < 4)
            throw new ArgumentOutOfRangeException(nameof(order), "A B+tree node needs room for at least four keys.");
        Identity = identity;
        Order = order;
        _first = _last = new Leaf(order);
        _root = _first;
    }

    public long Identity { get; }

    public int Order { get; }

    public int Count => _root.Total;

    public int Version { get; private set; }

    /// <summary>
    /// Checks every structural invariant: sorted keys across linked leaves, separators that bound their children,
    /// entry counts that add up, every node but the root at least half full, and all leaves at one depth. For tests.
    /// </summary>
    internal void Validate()
    {
        int depth = -1;
        ValidateNode(_root, null, null, 0, ref depth, isRoot: true);
        int counted = 0;
        FletValue? previous = null;
        Leaf? last = null;
        for (Leaf? leaf = _first; leaf is not null; leaf = leaf.Next)
        {
            if (leaf.Previous != last)
                throw new InvalidOperationException("A leaf's previous link is wrong.");
            for (int index = 0; index < leaf.Count; index++)
            {
                if (previous is { } before && FletKeyOrder.Compare(before, leaf.Keys[index]) >= 0)
                    throw new InvalidOperationException("Leaf keys are out of order.");
                previous = leaf.Keys[index];
                counted++;
            }
            last = leaf;
        }
        if (!ReferenceEquals(last, _last) || counted != Count)
            throw new InvalidOperationException("The leaf chain does not hold every entry.");
    }

    private void ValidateNode(Node node, FletValue? low, FletValue? high, int level, ref int leafDepth, bool isRoot)
    {
        if (!isRoot && node.Count < MinimumFill && !(ReferenceEquals(node, _last) && node.Count > 0))
            throw new InvalidOperationException($"A node holds {node.Count}, under the minimum {MinimumFill}.");
        if (node.Count > Order)
            throw new InvalidOperationException("A node overflows its order.");
        if (node is Leaf leaf)
        {
            if (leafDepth < 0)
                leafDepth = level;
            else if (leafDepth != level)
                throw new InvalidOperationException("Leaves sit at different depths.");
            if (leaf.Total != leaf.Count)
                throw new InvalidOperationException("A leaf's total is not its count.");
            for (int index = 0; index < leaf.Count; index++)
            {
                if (low is { } lower && FletKeyOrder.Compare(leaf.Keys[index], lower) < 0 ||
                    high is { } upper && FletKeyOrder.Compare(leaf.Keys[index], upper) >= 0)
                {
                    throw new InvalidOperationException("A key lies outside its separators.");
                }
            }
            return;
        }

        Branch branch = (Branch)node;
        int total = 0;
        for (int index = 0; index < branch.Count; index++)
        {
            FletValue? childLow = index == 0 ? low : branch.Keys[index - 1];
            FletValue? childHigh = index == branch.Count - 1 ? high : branch.Keys[index];
            ValidateNode(branch.Children[index], childLow, childHigh, level + 1, ref leafDepth, isRoot: false);
            if (branch.Sizes[index] != branch.Children[index].Total)
                throw new InvalidOperationException("A branch's size for a child is wrong.");
            total += branch.Sizes[index];
        }
        if (total != branch.Total)
            throw new InvalidOperationException("A branch's total is wrong.");
    }

    /// <summary>The number of levels, a leaf alone being one.</summary>
    internal int Height
    {
        get
        {
            int height = 1;
            for (Node node = _root; node is Branch branch; node = branch.Children[0])
                height++;
            return height;
        }
    }

    /// <summary>The family every key of this collection belongs to, decided by its first key.</summary>
    public bool TryAccept(FletValue key) =>
        FletKeyOrder.IsOrderable(key) && (Count == 0 || FletKeyOrder.AreComparable(_first.Keys[0], key));

    public bool ContainsKey(FletValue key) => TryFind(key, out _, out _);

    public FletValue First => _first.Keys[0];

    public FletValue Last => _last.Keys[_last.Count - 1];

    /// <summary>The greatest key not above <paramref name="key"/>, if any.</summary>
    public bool TryFloor(FletValue key, out FletValue floor)
    {
        floor = FletValue.Null;
        if (Count == 0 || !TryAccept(key))
            return false;
        Leaf leaf = FindLeaf(key);
        int index = UpperBound(leaf.Keys, leaf.Count, key) - 1;
        if (index >= 0)
        {
            floor = leaf.Keys[index];
            return true;
        }
        Leaf? previous = leaf.Previous;
        while (previous is not null && previous.Count == 0)
            previous = previous.Previous;
        if (previous is null)
            return false;
        floor = previous.Keys[previous.Count - 1];
        return true;
    }

    /// <summary>The least key not below <paramref name="key"/>, if any.</summary>
    public bool TryCeiling(FletValue key, out FletValue ceiling)
    {
        ceiling = FletValue.Null;
        if (Count == 0 || !TryAccept(key))
            return false;
        Leaf leaf = FindLeaf(key);
        int index = LowerBound(leaf.Keys, leaf.Count, key);
        if (index < leaf.Count)
        {
            ceiling = leaf.Keys[index];
            return true;
        }
        Leaf? next = leaf.Next;
        while (next is not null && next.Count == 0)
            next = next.Next;
        if (next is null)
            return false;
        ceiling = next.Keys[0];
        return true;
    }

    /// <summary>The keys from <paramref name="from"/> inclusive to <paramref name="to"/> exclusive, in order.</summary>
    public List<FletValue> Range(FletValue from, FletValue to)
    {
        List<FletValue> keys = [];
        if (Count == 0 || !TryAccept(from) || !TryAccept(to))
            return keys;
        Leaf? leaf = FindLeaf(from);
        int index = LowerBound(leaf.Keys, leaf.Count, from);
        while (leaf is not null)
        {
            for (; index < leaf.Count; index++)
            {
                if (FletKeyOrder.Compare(leaf.Keys[index], to) >= 0)
                    return keys;
                keys.Add(leaf.Keys[index]);
            }
            leaf = leaf.Next;
            index = 0;
        }
        return keys;
    }

    /// <summary>The key at a position in ascending order; sequential reads advance in O(1).</summary>
    public FletValue GetKeyAt(int index)
    {
        MoveCursorTo(index);
        return _cursorLeaf!.Keys[_cursorSlot];
    }

    /// <summary>
    /// The payload at a position in ascending order: what <c>for (key, value in sorted)</c> reads after the key at
    /// the same position, which the cursor already holds.
    /// </summary>
    private protected TPayload GetPayloadAt(int index)
    {
        MoveCursorTo(index);
        return _cursorLeaf!.Payloads[_cursorSlot];
    }

    private void MoveCursorTo(int index)
    {
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (_cursorVersion == Version && _cursorLeaf is not null && index == _cursorIndex)
            return;
        if (_cursorVersion == Version && _cursorLeaf is not null && index == _cursorIndex + 1)
        {
            _cursorSlot++;
            while (_cursorSlot >= _cursorLeaf.Count)
            {
                _cursorLeaf = _cursorLeaf.Next!;
                _cursorSlot = 0;
            }
        }
        else
        {
            (_cursorLeaf, _cursorSlot) = Locate(index);
        }
        _cursorIndex = index;
        _cursorVersion = Version;
    }

    private protected bool TryGetPayload(FletValue key, out TPayload payload)
    {
        if (TryFind(key, out Leaf? leaf, out int index))
        {
            payload = leaf!.Payloads[index];
            return true;
        }
        payload = default!;
        return false;
    }

    /// <summary>
    /// Stores a key, inserting it in order when it is new. The caller has checked <see cref="TryAccept"/>.
    /// Returns whether it was new.
    /// </summary>
    private protected bool Store(FletValue key, TPayload payload, bool replacePayload)
    {
        bool added = false;
        (Node Right, FletValue Separator)? split = Insert(_root, key, payload, replacePayload, ref added);
        if (split is { } grown)
        {
            Branch root = new(Order);
            root.Children[0] = _root;
            root.Children[1] = grown.Right;
            root.Sizes[0] = _root.Total;
            root.Sizes[1] = grown.Right.Total;
            root.Keys[0] = grown.Separator;
            root.Count = 2;
            root.Total = root.Sizes[0] + root.Sizes[1];
            _root = root;
        }
        return added;
    }

    private protected void Touch() => Version++;

    private protected bool RemoveKey(FletValue key)
    {
        if (Count == 0 || !TryAccept(key) || !Remove(_root, key))
            return false;
        if (_root is Branch { Count: 1 } onlyChild)
            _root = onlyChild.Children[0];
        Version++;
        return true;
    }

    public void Clear()
    {
        if (Count == 0)
            return;
        _first = _last = new Leaf(Order);
        _root = _first;
        Version++;
    }

    /// <summary>The entries in ascending key order; for display and host code, not for hot paths.</summary>
    private protected IEnumerable<(FletValue Key, TPayload Payload)> OrderedEntries()
    {
        int version = Version;
        for (Leaf? leaf = _first; leaf is not null; leaf = leaf.Next)
        {
            for (int index = 0; index < leaf.Count; index++)
            {
                if (version != Version)
                    throw new InvalidOperationException("The collection was modified while it was being read.");
                yield return (leaf.Keys[index], leaf.Payloads[index]);
            }
        }
    }

    private bool TryFind(FletValue key, out Leaf? leaf, out int index)
    {
        leaf = null;
        index = -1;
        if (Count == 0 || !TryAccept(key))
            return false;
        leaf = FindLeaf(key);
        index = LowerBound(leaf.Keys, leaf.Count, key);
        return index < leaf.Count && FletKeyOrder.Compare(leaf.Keys[index], key) == 0;
    }

    private Leaf FindLeaf(FletValue key)
    {
        Node node = _root;
        while (node is Branch branch)
            node = branch.Children[UpperBound(branch.Keys, branch.Count - 1, key)];
        return (Leaf)node;
    }

    private (Leaf Leaf, int Slot) Locate(int index)
    {
        Node node = _root;
        while (node is Branch branch)
        {
            int child = 0;
            while (index >= branch.Sizes[child])
                index -= branch.Sizes[child++];
            node = branch.Children[child];
        }
        return ((Leaf)node, index);
    }

    // The first index whose key is not below the probe.
    private static int LowerBound(FletValue[] keys, int count, FletValue probe)
    {
        int low = 0;
        int high = count;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (FletKeyOrder.Compare(keys[middle], probe) < 0)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }

    // The first index whose key is above the probe: in a branch, the child that holds the probe.
    private static int UpperBound(FletValue[] keys, int count, FletValue probe)
    {
        int low = 0;
        int high = count;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (FletKeyOrder.Compare(keys[middle], probe) <= 0)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }

    private (Node Right, FletValue Separator)? Insert(
        Node node,
        FletValue key,
        TPayload payload,
        bool replacePayload,
        ref bool added)
    {
        if (node is Leaf leaf)
        {
            int index = LowerBound(leaf.Keys, leaf.Count, key);
            if (index < leaf.Count && FletKeyOrder.Compare(leaf.Keys[index], key) == 0)
            {
                if (replacePayload)
                    leaf.Payloads[index] = payload;
                return null;
            }

            added = true;
            Array.Copy(leaf.Keys, index, leaf.Keys, index + 1, leaf.Count - index);
            Array.Copy(leaf.Payloads, index, leaf.Payloads, index + 1, leaf.Count - index);
            leaf.Keys[index] = key;
            leaf.Payloads[index] = payload;
            leaf.Count++;
            leaf.Total = leaf.Count;
            return leaf.Count > Order ? SplitLeaf(leaf, appending: leaf.Next is null && index == leaf.Count - 1) : null;
        }

        Branch branch = (Branch)node;
        int child = UpperBound(branch.Keys, branch.Count - 1, key);
        (Node Right, FletValue Separator)? split = Insert(branch.Children[child], key, payload, replacePayload,
            ref added);
        if (added)
        {
            branch.Sizes[child]++;
            branch.Total++;
        }
        if (split is not { } grown)
            return null;

        Array.Copy(branch.Keys, child, branch.Keys, child + 1, branch.Count - 1 - child);
        Array.Copy(branch.Children, child + 1, branch.Children, child + 2, branch.Count - child - 1);
        Array.Copy(branch.Sizes, child + 1, branch.Sizes, child + 2, branch.Count - child - 1);
        branch.Keys[child] = grown.Separator;
        branch.Children[child + 1] = grown.Right;
        branch.Sizes[child] = branch.Children[child].Total;
        branch.Sizes[child + 1] = grown.Right.Total;
        branch.Count++;
        return branch.Count > Order ? SplitBranch(branch) : null;
    }

    // A split normally halves the leaf. When keys arrive in ascending order (appending to the last leaf), an even
    // split would leave every left leaf half empty for good, so the left leaf keeps all but one entry instead and a
    // sequential load fills its leaves, as SQLite's and most databases' B-trees do. Only the last leaf may then sit
    // below half full, and it always has a left sibling to borrow from or merge with, so it never empties while the
    // tree holds anything. Branches, a sixty-fourth of the nodes, always split evenly.
    private (Node Right, FletValue Separator) SplitLeaf(Leaf leaf, bool appending)
    {
        int keep = appending ? leaf.Count - 1 : leaf.Count / 2;
        Leaf right = new(Order) { Count = leaf.Count - keep };
        Array.Copy(leaf.Keys, keep, right.Keys, 0, right.Count);
        Array.Copy(leaf.Payloads, keep, right.Payloads, 0, right.Count);
        Array.Clear(leaf.Keys, keep, right.Count);
        Array.Clear(leaf.Payloads, keep, right.Count);
        leaf.Count = keep;
        leaf.Total = keep;
        right.Total = right.Count;

        right.Next = leaf.Next;
        right.Previous = leaf;
        if (leaf.Next is not null)
            leaf.Next.Previous = right;
        else
            _last = right;
        leaf.Next = right;
        return (right, right.Keys[0]);
    }

    private (Node Right, FletValue Separator) SplitBranch(Branch branch)
    {
        // A branch with c children holds c - 1 separators; the one between the halves moves up.
        int keep = branch.Count / 2;
        Branch right = new(Order) { Count = branch.Count - keep };
        FletValue separator = branch.Keys[keep - 1];
        Array.Copy(branch.Children, keep, right.Children, 0, right.Count);
        Array.Copy(branch.Sizes, keep, right.Sizes, 0, right.Count);
        Array.Copy(branch.Keys, keep, right.Keys, 0, right.Count - 1);
        Array.Clear(branch.Children, keep, right.Count);
        Array.Clear(branch.Keys, keep - 1, right.Count);
        branch.Count = keep;
        branch.Total = SumSizes(branch);
        right.Total = SumSizes(right);
        return (right, separator);
    }

    private bool Remove(Node node, FletValue key)
    {
        if (node is Leaf leaf)
        {
            int index = LowerBound(leaf.Keys, leaf.Count, key);
            if (index >= leaf.Count || FletKeyOrder.Compare(leaf.Keys[index], key) != 0)
                return false;
            Array.Copy(leaf.Keys, index + 1, leaf.Keys, index, leaf.Count - index - 1);
            Array.Copy(leaf.Payloads, index + 1, leaf.Payloads, index, leaf.Count - index - 1);
            leaf.Count--;
            leaf.Keys[leaf.Count] = default;
            leaf.Payloads[leaf.Count] = default!;
            leaf.Total = leaf.Count;
            return true;
        }

        Branch branch = (Branch)node;
        int child = UpperBound(branch.Keys, branch.Count - 1, key);
        if (!Remove(branch.Children[child], key))
            return false;
        branch.Sizes[child]--;
        branch.Total--;
        if (branch.Children[child].Count < MinimumFill)
            Rebalance(branch, child);
        return true;
    }

    private int MinimumFill => Order / 2;

    private void Rebalance(Branch parent, int child)
    {
        Node node = parent.Children[child];
        Node? left = child > 0 ? parent.Children[child - 1] : null;
        Node? right = child + 1 < parent.Count ? parent.Children[child + 1] : null;
        if (left is not null && left.Count > MinimumFill)
        {
            BorrowFromLeft(parent, child, left, node);
            return;
        }
        if (right is not null && right.Count > MinimumFill)
        {
            BorrowFromRight(parent, child, node, right);
            return;
        }
        if (left is not null)
            Merge(parent, child - 1);
        else if (right is not null)
            Merge(parent, child);
    }

    private static void BorrowFromLeft(Branch parent, int child, Node left, Node node)
    {
        if (node is Leaf leaf)
        {
            Leaf donor = (Leaf)left;
            Array.Copy(leaf.Keys, 0, leaf.Keys, 1, leaf.Count);
            Array.Copy(leaf.Payloads, 0, leaf.Payloads, 1, leaf.Count);
            leaf.Keys[0] = donor.Keys[donor.Count - 1];
            leaf.Payloads[0] = donor.Payloads[donor.Count - 1];
            donor.Count--;
            donor.Keys[donor.Count] = default;
            donor.Payloads[donor.Count] = default!;
            leaf.Count++;
            donor.Total = donor.Count;
            leaf.Total = leaf.Count;
            parent.Keys[child - 1] = leaf.Keys[0];
            parent.Sizes[child - 1]--;
            parent.Sizes[child]++;
            return;
        }

        Branch branch = (Branch)node;
        Branch giver = (Branch)left;
        int moved = giver.Sizes[giver.Count - 1];
        Array.Copy(branch.Children, 0, branch.Children, 1, branch.Count);
        Array.Copy(branch.Sizes, 0, branch.Sizes, 1, branch.Count);
        Array.Copy(branch.Keys, 0, branch.Keys, 1, branch.Count - 1);
        branch.Children[0] = giver.Children[giver.Count - 1];
        branch.Sizes[0] = moved;
        branch.Keys[0] = parent.Keys[child - 1];
        parent.Keys[child - 1] = giver.Keys[giver.Count - 2];
        giver.Children[giver.Count - 1] = null!;
        giver.Keys[giver.Count - 2] = default;
        giver.Count--;
        branch.Count++;
        giver.Total -= moved;
        branch.Total += moved;
        parent.Sizes[child - 1] -= moved;
        parent.Sizes[child] += moved;
    }

    private static void BorrowFromRight(Branch parent, int child, Node node, Node right)
    {
        if (node is Leaf leaf)
        {
            Leaf donor = (Leaf)right;
            leaf.Keys[leaf.Count] = donor.Keys[0];
            leaf.Payloads[leaf.Count] = donor.Payloads[0];
            leaf.Count++;
            Array.Copy(donor.Keys, 1, donor.Keys, 0, donor.Count - 1);
            Array.Copy(donor.Payloads, 1, donor.Payloads, 0, donor.Count - 1);
            donor.Count--;
            donor.Keys[donor.Count] = default;
            donor.Payloads[donor.Count] = default!;
            donor.Total = donor.Count;
            leaf.Total = leaf.Count;
            parent.Keys[child] = donor.Keys[0];
            parent.Sizes[child]++;
            parent.Sizes[child + 1]--;
            return;
        }

        Branch branch = (Branch)node;
        Branch giver = (Branch)right;
        int moved = giver.Sizes[0];
        branch.Children[branch.Count] = giver.Children[0];
        branch.Sizes[branch.Count] = moved;
        branch.Keys[branch.Count - 1] = parent.Keys[child];
        parent.Keys[child] = giver.Keys[0];
        Array.Copy(giver.Children, 1, giver.Children, 0, giver.Count - 1);
        Array.Copy(giver.Sizes, 1, giver.Sizes, 0, giver.Count - 1);
        Array.Copy(giver.Keys, 1, giver.Keys, 0, giver.Count - 2);
        giver.Children[giver.Count - 1] = null!;
        giver.Keys[giver.Count - 2] = default;
        giver.Count--;
        branch.Count++;
        giver.Total -= moved;
        branch.Total += moved;
        parent.Sizes[child] += moved;
        parent.Sizes[child + 1] -= moved;
    }

    // Merges the child at position + 1 into the child at position, and drops the separator between them.
    private void Merge(Branch parent, int position)
    {
        Node left = parent.Children[position];
        Node right = parent.Children[position + 1];
        if (left is Leaf leftLeaf)
        {
            Leaf rightLeaf = (Leaf)right;
            Array.Copy(rightLeaf.Keys, 0, leftLeaf.Keys, leftLeaf.Count, rightLeaf.Count);
            Array.Copy(rightLeaf.Payloads, 0, leftLeaf.Payloads, leftLeaf.Count, rightLeaf.Count);
            leftLeaf.Count += rightLeaf.Count;
            leftLeaf.Total = leftLeaf.Count;
            leftLeaf.Next = rightLeaf.Next;
            if (rightLeaf.Next is not null)
                rightLeaf.Next.Previous = leftLeaf;
            else
                _last = leftLeaf;
            if (ReferenceEquals(_cursorLeaf, rightLeaf))
                _cursorVersion = -1;
        }
        else
        {
            Branch leftBranch = (Branch)left;
            Branch rightBranch = (Branch)right;
            leftBranch.Keys[leftBranch.Count - 1] = parent.Keys[position];
            Array.Copy(rightBranch.Keys, 0, leftBranch.Keys, leftBranch.Count, rightBranch.Count - 1);
            Array.Copy(rightBranch.Children, 0, leftBranch.Children, leftBranch.Count, rightBranch.Count);
            Array.Copy(rightBranch.Sizes, 0, leftBranch.Sizes, leftBranch.Count, rightBranch.Count);
            leftBranch.Count += rightBranch.Count;
            leftBranch.Total += rightBranch.Total;
        }

        parent.Sizes[position] += parent.Sizes[position + 1];
        Array.Copy(parent.Keys, position + 1, parent.Keys, position, parent.Count - 2 - position);
        Array.Copy(parent.Children, position + 2, parent.Children, position + 1, parent.Count - position - 2);
        Array.Copy(parent.Sizes, position + 2, parent.Sizes, position + 1, parent.Count - position - 2);
        parent.Count--;
        parent.Children[parent.Count] = null!;
        parent.Keys[parent.Count - 1] = default;
    }

    private static int SumSizes(Branch branch)
    {
        int total = 0;
        for (int index = 0; index < branch.Count; index++)
            total += branch.Sizes[index];
        return total;
    }

    private abstract class Node
    {
        // Keys held, for a leaf; children held, for a branch.
        public int Count;

        // Entries in the whole subtree.
        public int Total;
    }

    // Arrays are one slot longer than the order, so a node can overflow by one before it splits.
    private sealed class Leaf(int order) : Node
    {
        public readonly FletValue[] Keys = new FletValue[order + 1];
        public readonly TPayload[] Payloads = new TPayload[order + 1];
        public Leaf? Next;
        public Leaf? Previous;
    }

    private sealed class Branch(int order) : Node
    {
        public readonly FletValue[] Keys = new FletValue[order];
        public readonly Node[] Children = new Node[order + 1];
        public readonly int[] Sizes = new int[order + 1];
    }
}

/// <summary>A mutable map ordered by key, with range queries: <c>SortedMap&lt;K, V&gt;</c>.</summary>
internal sealed class FletSortedMap : FletSortedTable<FletValue>
{
    public FletSortedMap(long identity, int order = DefaultOrder)
        : base(identity, order)
    {
    }

    public IEnumerable<KeyValuePair<FletValue, FletValue>> Entries
    {
        get
        {
            foreach ((FletValue key, FletValue value) in OrderedEntries())
                yield return new KeyValuePair<FletValue, FletValue>(key, value);
        }
    }

    public bool TryGetValue(FletValue key, out FletValue value) => TryGetPayload(key, out value);

    /// <summary>The value of the entry whose key <see cref="FletSortedTable{TPayload}.GetKeyAt"/> gives.</summary>
    public FletValue GetValueAt(int index) => GetPayloadAt(index);

    /// <summary>Stores a value for a key the caller has checked with <c>TryAccept</c>; every store moves the version.</summary>
    public void Set(FletValue key, FletValue value)
    {
        Store(key, value, replacePayload: true);
        Touch();
    }

    public bool Remove(FletValue key) => RemoveKey(key);
}

/// <summary>A mutable set kept in order, with range queries: <c>SortedSet&lt;T&gt;</c>.</summary>
internal sealed class FletSortedSet : FletSortedTable<FletSortedSet.NoPayload>
{
    public FletSortedSet(long identity, int order = DefaultOrder)
        : base(identity, order)
    {
    }

    public IEnumerable<FletValue> Values
    {
        get
        {
            foreach ((FletValue key, NoPayload _) in OrderedEntries())
                yield return key;
        }
    }

    public bool Contains(FletValue value) => ContainsKey(value);

    /// <summary>Adds a value the caller has checked with <c>TryAccept</c>; returns whether it was absent.</summary>
    public bool Add(FletValue value)
    {
        if (!Store(value, default, replacePayload: false))
            return false;
        Touch();
        return true;
    }

    public bool Remove(FletValue value) => RemoveKey(value);

    internal readonly struct NoPayload;
}
