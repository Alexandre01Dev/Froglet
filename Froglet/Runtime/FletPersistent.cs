using System.Collections;
using System.Numerics;

namespace Froglet.Runtime;

/// <summary>
/// An immutable list with structural sharing: Clojure's persistent vector, a 32-way trie of leaves plus a tail.
/// </summary>
/// <remarks>
/// <para>
/// Reading index <c>i</c> walks one node per five bits of <c>i</c>, O(log₃₂ n), which is at most seven nodes for
/// any list that fits in memory and two for a list of a thousand. The last up-to-32 elements live in a separate tail,
/// so <c>add</c> usually copies only the tail, O(1) amortised in practice; when the tail fills it moves into the
/// trie, copying the one path it lands on. <c>set</c> copies the path to one leaf, O(log₃₂ n). Every unchanged node
/// is shared between the old list and the new one, which is what makes keeping old versions cheap.
/// </para>
/// <para>
/// A persistent list is a value, not an object: two lists with equal elements are equal and hash alike, and one can
/// be a field of an immutable record. It holds values that existed before it, so it can never contain itself, which
/// keeps the record/enum partition of the heap acyclic (FROGLET_SPEC.md §2.7.1).
/// </para>
/// </remarks>
internal sealed class FletPersistentList : IReadOnlyList<FletValue>
{
    private const int Bits = 5;
    private const int Width = 1 << Bits;
    private const int Mask = Width - 1;

    // A branch is an object[Width] of branches or leaves; a leaf is a FletValue[Width]. Absent children are null.
    private static readonly object[] EmptyBranch = new object[Width];

    public static FletPersistentList Empty { get; } = new(0, Bits, EmptyBranch, []);

    private readonly int _count;
    private readonly int _shift;
    private readonly object[] _root;
    private readonly FletValue[] _tail;

    private FletPersistentList(int count, int shift, object[] root, FletValue[] tail)
    {
        _count = count;
        _shift = shift;
        _root = root;
        _tail = tail;
    }

    public int Count => _count;

    public FletValue this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            return LeafFor(index)[index & Mask];
        }
    }

    public FletValue Last => this[_count - 1];

    /// <summary>Builds a list from values in order, leaf by leaf rather than element by element.</summary>
    public static FletPersistentList Create(IReadOnlyList<FletValue> values)
    {
        if (values.Count == 0)
            return Empty;

        int tailLength = (values.Count - 1) % Width + 1;
        int treeCount = values.Count - tailLength;
        object[] root = EmptyBranch;
        int shift = Bits;
        for (int start = 0; start < treeCount; start += Width)
        {
            FletValue[] leaf = new FletValue[Width];
            for (int offset = 0; offset < Width; offset++)
                leaf[offset] = values[start + offset];
            (root, shift) = PushLeaf(root, shift, start, leaf);
        }

        FletValue[] tail = new FletValue[tailLength];
        for (int offset = 0; offset < tailLength; offset++)
            tail[offset] = values[treeCount + offset];
        return new FletPersistentList(values.Count, shift, root, tail);
    }

    /// <summary>A new list with <paramref name="value"/> appended; this one is unchanged.</summary>
    public FletPersistentList Add(FletValue value)
    {
        if (_count - TailOffset < Width)
        {
            FletValue[] tail = new FletValue[_tail.Length + 1];
            Array.Copy(_tail, tail, _tail.Length);
            tail[^1] = value;
            return new FletPersistentList(_count + 1, _shift, _root, tail);
        }

        (object[] root, int shift) = PushLeaf(_root, _shift, TailOffset, _tail);
        return new FletPersistentList(_count + 1, shift, root, [value]);
    }

    /// <summary>A new list with index <paramref name="index"/> replaced. The caller checks the bounds.</summary>
    public FletPersistentList Set(int index, FletValue value)
    {
        if ((uint)index >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (index >= TailOffset)
        {
            FletValue[] tail = (FletValue[])_tail.Clone();
            tail[index & Mask] = value;
            return new FletPersistentList(_count, _shift, _root, tail);
        }

        return new FletPersistentList(_count, _shift, AssociateBranch(_shift, _root, index, value), _tail);
    }

    /// <summary>A new list without its last element. The caller checks that this one is not empty.</summary>
    public FletPersistentList RemoveLast()
    {
        if (_count == 0)
            throw new InvalidOperationException("The PersistentList is empty.");
        if (_count == 1)
            return Empty;
        if (_count - TailOffset > 1)
            return new FletPersistentList(_count - 1, _shift, _root, _tail[..^1]);

        // The tail held one element: the last leaf of the trie becomes the tail.
        FletValue[] tail = LeafFor(_count - 2);
        object[] root = PopTail(_shift, _root) ?? EmptyBranch;
        int shift = _shift;
        if (shift > Bits && root[1] is null)
        {
            root = (object[])root[0];
            shift -= Bits;
        }
        return new FletPersistentList(_count - 1, shift, root, tail);
    }

    public bool Contains(FletValue value)
    {
        foreach (FletValue item in this)
        {
            if (item.Equals(value))
                return true;
        }
        return false;
    }

    public IEnumerator<FletValue> GetEnumerator()
    {
        // Leaves start on multiples of 32, the tail included, so the walk is one leaf lookup per 32 elements.
        for (int start = 0; start < _count; start += Width)
        {
            FletValue[] leaf = LeafFor(start);
            int end = Math.Min(Width, _count - start);
            for (int offset = 0; offset < end; offset++)
                yield return leaf[offset];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private int TailOffset => _count < Width ? 0 : ((_count - 1) >> Bits) << Bits;

    private FletValue[] LeafFor(int index)
    {
        if (index >= TailOffset)
            return _tail;
        object node = _root;
        for (int level = _shift; level > 0; level -= Bits)
            node = ((object[])node)[(index >> level) & Mask];
        return (FletValue[])node;
    }

    // Moves a full 32-element leaf into a trie holding treeCount elements, growing a level when the root is full.
    private static (object[] Root, int Shift) PushLeaf(object[] root, int shift, int treeCount, FletValue[] leaf)
    {
        int count = treeCount + Width;
        if ((count >> Bits) > (1 << shift))
        {
            object[] grown = new object[Width];
            grown[0] = root;
            grown[1] = NewPath(shift, leaf);
            return (grown, shift + Bits);
        }
        return (PushTail(count, shift, root, leaf), shift);
    }

    private static object[] PushTail(int count, int level, object[] parent, FletValue[] leaf)
    {
        int child = ((count - 1) >> level) & Mask;
        object[] copy = (object[])parent.Clone();
        if (level == Bits)
        {
            copy[child] = leaf;
        }
        else
        {
            copy[child] = parent[child] is object[] existing
                ? PushTail(count, level - Bits, existing, leaf)
                : NewPath(level - Bits, leaf);
        }
        return copy;
    }

    private static object NewPath(int level, FletValue[] leaf)
    {
        if (level == 0)
            return leaf;
        object[] branch = new object[Width];
        branch[0] = NewPath(level - Bits, leaf);
        return branch;
    }

    private static object[] AssociateBranch(int level, object[] branch, int index, FletValue value)
    {
        object[] copy = (object[])branch.Clone();
        int child = (index >> level) & Mask;
        if (level == Bits)
        {
            FletValue[] leaf = (FletValue[])((FletValue[])branch[child]).Clone();
            leaf[index & Mask] = value;
            copy[child] = leaf;
        }
        else
        {
            copy[child] = AssociateBranch(level - Bits, (object[])branch[child], index, value);
        }
        return copy;
    }

    private object[]? PopTail(int level, object[] branch)
    {
        int child = ((_count - 2) >> level) & Mask;
        if (level > Bits)
        {
            object[]? popped = PopTail(level - Bits, (object[])branch[child]);
            if (popped is null && child == 0)
                return null;
            object[] copy = (object[])branch.Clone();
            copy[child] = popped!;
            return copy;
        }
        if (child == 0)
            return null;
        object[] trimmed = (object[])branch.Clone();
        trimmed[child] = null!;
        return trimmed;
    }
}

/// <summary>
/// An immutable map with structural sharing: a hash array mapped trie in the CHAMP layout (Steindorfer and Vinju).
/// </summary>
/// <remarks>
/// <para>
/// Each node holds a bitmap of the 32 hash fragments it stores inline and a second bitmap of the fragments that lead
/// to a child node, each with a dense array, so a node is no larger than what it holds. A lookup consumes five bits of
/// the key's hash per level: O(log₃₂ n), at most seven levels for a 32-bit hash, then a list for the keys whose
/// whole hash is equal. <c>set</c> and <c>remove</c> copy the path they change, O(log₃₂ n), and share the rest.
/// </para>
/// <para>
/// The layout is canonical: a removal that leaves a child with a single entry pulls that entry back into its parent.
/// Two maps holding the same entries therefore have the same shape, whatever order built them, and iterate in the
/// same order. That order follows the keys' hashes, not insertion; Froglet's value hashes are deterministic
/// (<see cref="FletHashing"/>), so it is the same in every run. Function and Error keys hash by identity and have no
/// such guarantee.
/// </para>
/// </remarks>
internal sealed class FletPersistentMap
{
    public static FletPersistentMap Empty { get; } = new(BitmapNode.EmptyNode, 0);

    private readonly Node _root;
    private FletValue[]? _flattened;

    private FletPersistentMap(Node root, int count)
    {
        _root = root;
        Count = count;
    }

    public int Count { get; }

    public static FletPersistentMap Create(IEnumerable<KeyValuePair<FletValue, FletValue>> entries)
    {
        FletPersistentMap map = Empty;
        foreach (KeyValuePair<FletValue, FletValue> entry in entries)
            map = map.Set(entry.Key, entry.Value);
        return map;
    }

    public bool TryGetValue(FletValue key, out FletValue value) => _root.TryFind(key, Hash(key), 0, out value);

    public bool ContainsKey(FletValue key) => TryGetValue(key, out _);

    /// <summary>A new map with <paramref name="key"/> bound to <paramref name="value"/>; this one is unchanged.</summary>
    public FletPersistentMap Set(FletValue key, FletValue value)
    {
        bool added = false;
        Node root = _root.Set(key, value, Hash(key), 0, ref added);
        return ReferenceEquals(root, _root) ? this : new FletPersistentMap(root, Count + (added ? 1 : 0));
    }

    /// <summary>A new map without <paramref name="key"/>, or this one when the key was absent.</summary>
    public FletPersistentMap Remove(FletValue key)
    {
        bool removed = false;
        Node root = _root.Remove(key, Hash(key), 0, ref removed);
        return removed ? new FletPersistentMap(root, Count - 1) : this;
    }

    /// <summary>The key at an iteration position. The first call flattens the map once; it is immutable.</summary>
    public FletValue GetKeyAt(int index)
    {
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        return Flattened[index * 2];
    }

    /// <summary>The value bound to the key <see cref="GetKeyAt"/> gives at the same position.</summary>
    public FletValue GetValueAt(int index)
    {
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        return Flattened[index * 2 + 1];
    }

    /// <summary>Keys and values interleaved in iteration order: the map's structural children.</summary>
    internal IReadOnlyList<FletValue> Flattened
    {
        get
        {
            if (_flattened is { } existing)
                return existing;
            FletValue[] flattened = new FletValue[Count * 2];
            int written = 0;
            _root.Flatten(flattened, ref written);
            _flattened = flattened;
            return flattened;
        }
    }

    public IEnumerable<KeyValuePair<FletValue, FletValue>> Entries
    {
        get
        {
            IReadOnlyList<FletValue> flattened = Flattened;
            for (int index = 0; index < flattened.Count; index += 2)
                yield return new KeyValuePair<FletValue, FletValue>(flattened[index], flattened[index + 1]);
        }
    }

    private static int Hash(FletValue key) => (int)FletHashing.Finalize((uint)key.GetHashCode());

    private abstract class Node
    {
        public abstract bool TryFind(FletValue key, int hash, int shift, out FletValue value);

        public abstract Node Set(FletValue key, FletValue value, int hash, int shift, ref bool added);

        public abstract Node Remove(FletValue key, int hash, int shift, ref bool removed);

        /// <summary>Whether the node holds exactly one entry and no child: a parent inlines such a node.</summary>
        public abstract bool IsSingleEntry { get; }

        public abstract void Flatten(FletValue[] target, ref int written);

        // The entry of a single-entry node, for the parent that inlines it.
        public abstract (FletValue Key, FletValue Value) SingleEntry { get; }

        protected static Node Pair(FletValue key1, FletValue value1, int hash1,
            FletValue key2, FletValue value2, int hash2, int shift)
        {
            // Past the last fragment every bit has matched, so the two hashes are equal.
            if (shift >= 32)
                return new CollisionNode(hash1, [key1, value1, key2, value2]);

            int fragment1 = Fragment(hash1, shift);
            int fragment2 = Fragment(hash2, shift);
            if (fragment1 != fragment2)
            {
                uint dataMap = (1u << fragment1) | (1u << fragment2);
                FletValue[] data = fragment1 < fragment2
                    ? [key1, value1, key2, value2]
                    : [key2, value2, key1, value1];
                return new BitmapNode(dataMap, 0, data, []);
            }

            Node child = Pair(key1, value1, hash1, key2, value2, hash2, shift + 5);
            return new BitmapNode(0, 1u << fragment1, [], [child]);
        }

        protected static int Fragment(int hash, int shift) => (int)(((uint)hash >> shift) & 31);
    }

    private sealed class BitmapNode(uint dataMap, uint nodeMap, FletValue[] data, Node[] nodes) : Node
    {
        public static readonly BitmapNode EmptyNode = new(0, 0, [], []);

        private readonly uint _dataMap = dataMap;
        private readonly uint _nodeMap = nodeMap;
        private readonly FletValue[] _data = data;
        private readonly Node[] _nodes = nodes;

        public override bool IsSingleEntry => _nodes.Length == 0 && _data.Length == 2;

        public override (FletValue Key, FletValue Value) SingleEntry => (_data[0], _data[1]);

        public override bool TryFind(FletValue key, int hash, int shift, out FletValue value)
        {
            uint bit = 1u << Fragment(hash, shift);
            if ((_dataMap & bit) != 0)
            {
                int index = DataIndex(bit);
                if (_data[index * 2].Equals(key))
                {
                    value = _data[index * 2 + 1];
                    return true;
                }
            }
            else if ((_nodeMap & bit) != 0)
            {
                return _nodes[NodeIndex(bit)].TryFind(key, hash, shift + 5, out value);
            }

            value = default;
            return false;
        }

        public override Node Set(FletValue key, FletValue value, int hash, int shift, ref bool added)
        {
            uint bit = 1u << Fragment(hash, shift);
            if ((_dataMap & bit) != 0)
            {
                int index = DataIndex(bit);
                FletValue existingKey = _data[index * 2];
                FletValue existingValue = _data[index * 2 + 1];
                if (existingKey.Equals(key))
                {
                    if (existingValue.Equals(value))
                        return this;
                    FletValue[] replaced = (FletValue[])_data.Clone();
                    replaced[index * 2 + 1] = value;
                    return new BitmapNode(_dataMap, _nodeMap, replaced, _nodes);
                }

                // Two keys on one fragment: both move down into a new child.
                added = true;
                Node child = Pair(existingKey, existingValue, Hash(existingKey), key, value, hash, shift + 5);
                return new BitmapNode(
                    _dataMap & ~bit,
                    _nodeMap | bit,
                    RemoveEntryAt(_data, index),
                    InsertAt(_nodes, NodeIndex(bit, _nodeMap | bit), child));
            }

            if ((_nodeMap & bit) != 0)
            {
                int index = NodeIndex(bit);
                Node child = _nodes[index].Set(key, value, hash, shift + 5, ref added);
                if (ReferenceEquals(child, _nodes[index]))
                    return this;
                Node[] nodes = (Node[])_nodes.Clone();
                nodes[index] = child;
                return new BitmapNode(_dataMap, _nodeMap, _data, nodes);
            }

            added = true;
            return new BitmapNode(
                _dataMap | bit,
                _nodeMap,
                InsertEntryAt(_data, DataIndex(bit, _dataMap | bit), key, value),
                _nodes);
        }

        public override Node Remove(FletValue key, int hash, int shift, ref bool removed)
        {
            uint bit = 1u << Fragment(hash, shift);
            if ((_dataMap & bit) != 0)
            {
                int index = DataIndex(bit);
                if (!_data[index * 2].Equals(key))
                    return this;
                removed = true;
                return new BitmapNode(_dataMap & ~bit, _nodeMap, RemoveEntryAt(_data, index), _nodes);
            }

            if ((_nodeMap & bit) == 0)
                return this;

            int nodeIndex = NodeIndex(bit);
            Node child = _nodes[nodeIndex].Remove(key, hash, shift + 5, ref removed);
            if (!removed)
                return this;
            if (child.IsSingleEntry)
            {
                // The canonical form: a child left with one entry gives it back to its parent.
                (FletValue singleKey, FletValue singleValue) = child.SingleEntry;
                return new BitmapNode(
                    _dataMap | bit,
                    _nodeMap & ~bit,
                    InsertEntryAt(_data, DataIndex(bit, _dataMap | bit), singleKey, singleValue),
                    RemoveAt(_nodes, nodeIndex));
            }

            Node[] nodes = (Node[])_nodes.Clone();
            nodes[nodeIndex] = child;
            return new BitmapNode(_dataMap, _nodeMap, _data, nodes);
        }

        public override void Flatten(FletValue[] target, ref int written)
        {
            Array.Copy(_data, 0, target, written, _data.Length);
            written += _data.Length;
            foreach (Node node in _nodes)
                node.Flatten(target, ref written);
        }

        private int DataIndex(uint bit) => DataIndex(bit, _dataMap);

        private int NodeIndex(uint bit) => NodeIndex(bit, _nodeMap);

        private static int DataIndex(uint bit, uint map) => BitOperations.PopCount(map & (bit - 1));

        private static int NodeIndex(uint bit, uint map) => BitOperations.PopCount(map & (bit - 1));

        private static FletValue[] InsertEntryAt(FletValue[] data, int index, FletValue key, FletValue value)
        {
            FletValue[] copy = new FletValue[data.Length + 2];
            Array.Copy(data, copy, index * 2);
            copy[index * 2] = key;
            copy[index * 2 + 1] = value;
            Array.Copy(data, index * 2, copy, index * 2 + 2, data.Length - index * 2);
            return copy;
        }

        private static FletValue[] RemoveEntryAt(FletValue[] data, int index)
        {
            FletValue[] copy = new FletValue[data.Length - 2];
            Array.Copy(data, copy, index * 2);
            Array.Copy(data, index * 2 + 2, copy, index * 2, data.Length - index * 2 - 2);
            return copy;
        }

        private static Node[] InsertAt(Node[] nodes, int index, Node node)
        {
            Node[] copy = new Node[nodes.Length + 1];
            Array.Copy(nodes, copy, index);
            copy[index] = node;
            Array.Copy(nodes, index, copy, index + 1, nodes.Length - index);
            return copy;
        }

        private static Node[] RemoveAt(Node[] nodes, int index)
        {
            Node[] copy = new Node[nodes.Length - 1];
            Array.Copy(nodes, copy, index);
            Array.Copy(nodes, index + 1, copy, index, nodes.Length - index - 1);
            return copy;
        }
    }

    // Keys whose whole 32-bit hash is equal, below the last level of fragments, in a plain list.
    private sealed class CollisionNode(int hash, FletValue[] data) : Node
    {
        private readonly int _hash = hash;
        private readonly FletValue[] _data = data;

        public override bool IsSingleEntry => _data.Length == 2;

        public override (FletValue Key, FletValue Value) SingleEntry => (_data[0], _data[1]);

        public override bool TryFind(FletValue key, int hash, int shift, out FletValue value)
        {
            for (int index = 0; index < _data.Length; index += 2)
            {
                if (_data[index].Equals(key))
                {
                    value = _data[index + 1];
                    return true;
                }
            }
            value = default;
            return false;
        }

        public override Node Set(FletValue key, FletValue value, int hash, int shift, ref bool added)
        {
            for (int index = 0; index < _data.Length; index += 2)
            {
                if (!_data[index].Equals(key))
                    continue;
                if (_data[index + 1].Equals(value))
                    return this;
                FletValue[] replaced = (FletValue[])_data.Clone();
                replaced[index + 1] = value;
                return new CollisionNode(_hash, replaced);
            }

            added = true;
            FletValue[] grown = new FletValue[_data.Length + 2];
            Array.Copy(_data, grown, _data.Length);
            grown[^2] = key;
            grown[^1] = value;
            return new CollisionNode(_hash, grown);
        }

        public override Node Remove(FletValue key, int hash, int shift, ref bool removed)
        {
            for (int index = 0; index < _data.Length; index += 2)
            {
                if (!_data[index].Equals(key))
                    continue;
                removed = true;
                FletValue[] shrunk = new FletValue[_data.Length - 2];
                Array.Copy(_data, shrunk, index);
                Array.Copy(_data, index + 2, shrunk, index, _data.Length - index - 2);
                return new CollisionNode(_hash, shrunk);
            }
            return this;
        }

        public override void Flatten(FletValue[] target, ref int written)
        {
            Array.Copy(_data, 0, target, written, _data.Length);
            written += _data.Length;
        }
    }
}
