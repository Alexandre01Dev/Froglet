using System.Diagnostics;
using System.Globalization;

namespace FrogletBenchmarks.Suite;

/// <summary>
/// The C# counterparts of the suite's kernels: the same program, written as a C# programmer would.
/// </summary>
/// <remarks>
/// <para>
/// "The same program" is the rule each one is held to, and it is the README's rule: where the Froglet
/// program allocates — a record, a class instance, an enum value, a string — the C# one allocates too, with a
/// C# record or class. Writing it with structs and no allocation would measure a different program and
/// flatter C# for a choice Froglet cannot make. Where Froglet has a value type (a struct, an optional), C#
/// uses its own.
/// </para>
/// <para>
/// Within that rule each one is idiomatic: pattern matching over records for enums, delegates for closures,
/// a <see cref="Dictionary{TKey,TValue}"/> for a map, exceptions for <c>throw</c>. None is tuned, and none
/// uses unchecked tricks Froglet could not.
/// </para>
/// </remarks>
internal static class CSharpCounterparts
{
    internal static class Calls
    {
        private static long Fib(long n) => n < 2 ? n : Fib(n - 1) + Fib(n - 2);

        internal static long Run(int iterations)
        {
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
                checksum += Fib(10 + index % 8);
            return checksum;
        }
    }

    internal static class Closures
    {
        private static long Apply(Func<long, long> f, long value) => f(value);

        /// <remarks>
        /// <c>total</c> is captured, so it lives in a closure object created once; <c>bias</c> is declared in
        /// the loop and captured, so each iteration gets a fresh closure object and delegate — what Froglet's
        /// fresh cell per iteration is.
        /// </remarks>
        internal static long Run(int iterations)
        {
            long total = 0;
            Func<long, long> accumulate = amount =>
            {
                total += amount;
                return total;
            };
            Func<long, long> triple = x => x * 3;
            for (long index = 0; index < iterations; index++)
            {
                long bias = index % 5;
                Func<long, long> shift = x => x + bias;
                accumulate(Apply(shift, Apply(triple, index % 97)));
            }

            return total;
        }
    }

    internal static class Methods
    {
        private sealed class Counter
        {
            public long Value { get; private set; }

            public long Steps { get; private set; }

            public long Add(long amount)
            {
                Value += amount;
                Steps += 1;
                return Value;
            }

            public void Reset() => Value = 0;
        }

        internal static long Run(int iterations)
        {
            Counter counter = new();
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                counter.Add(index % 97);
                if (counter.Value > 100000)
                {
                    checksum += counter.Value;
                    counter.Reset();
                }
            }

            return checksum + counter.Value + counter.Steps;
        }
    }

    internal static class Objects
    {
        private sealed class Vector(long x, long y)
        {
            public long X { get; } = x;

            public long Y { get; } = y;

            public long Dot(Vector other) => X * other.X + Y * other.Y;
        }

        internal static long Run(int iterations)
        {
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                Vector a = new(index % 97, index % 13);
                Vector b = new(index % 7, 3);
                checksum += a.Dot(b);
            }

            return checksum;
        }
    }

    internal static class Dispatch
    {
        private interface IShape
        {
            long Area();
        }

        private sealed class Square(long side) : IShape
        {
            public long Area() => side * side;
        }

        private sealed class Rect(long width, long height) : IShape
        {
            public long Area() => width * height;
        }

        internal static long Run(int iterations)
        {
            List<IShape> shapes = [];
            for (long index = 0; index < 64; index++)
                shapes.Add(index % 2 == 0 ? new Square(index % 13) : new Rect(index % 7, index % 11));

            long checksum = 0;
            long passes = iterations / 64;
            for (long pass = 0; pass < passes; pass++)
            {
                foreach (IShape shape in shapes)
                    checksum += shape.Area();
            }

            return checksum;
        }
    }

    internal static class Enums
    {
        private abstract record Shape;

        private sealed record Circle(long Radius) : Shape;

        private sealed record Rect(long Width, long Height) : Shape;

        private sealed record Empty : Shape;

        private enum Direction
        {
            North,
            East,
            South,
            West
        }

        private static long Area(Shape shape) => shape switch
        {
            Circle(var radius) => 3 * radius * radius,
            Rect(var width, var height) => width * height,
            Empty => 0,
            _ => throw new UnreachableException()
        };

        private static Direction Turn(Direction direction) => direction switch
        {
            Direction.North => Direction.East,
            Direction.East => Direction.South,
            Direction.South => Direction.West,
            _ => Direction.North
        };

        private static long Ordinal(Direction direction) => direction switch
        {
            Direction.North => 0,
            Direction.East => 1,
            Direction.South => 2,
            _ => 3
        };

        internal static long Run(int iterations)
        {
            long checksum = 0;
            Direction heading = Direction.North;
            for (long index = 0; index < iterations; index++)
            {
                Shape shape = (index % 3) switch
                {
                    0 => new Circle(index % 13),
                    1 => new Rect(index % 7, index % 11),
                    _ => new Empty()
                };
                checksum += Area(shape) + Ordinal(heading);
                heading = Turn(heading);
            }

            return checksum;
        }
    }

    internal static class Results
    {
        private abstract record Result;

        private sealed record Ok(long Value) : Result;

        private sealed record Err(string Message) : Result;

        private static Result Parse(long value) =>
            value % 10 == 0 ? new Err("multiple of ten") : new Ok(value * 2);

        /// <summary>The two `?` of the Froglet version: return the error as soon as one arrives.</summary>
        private static Result Combine(long a, long b)
        {
            Result first = Parse(a);
            if (first is not Ok(var left))
                return first;
            Result second = Parse(b);
            if (second is not Ok(var right))
                return second;
            return new Ok(left + right);
        }

        internal static long Run(int iterations)
        {
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                switch (Combine(index % 97, index % 89))
                {
                    case Ok(var value):
                        checksum += value;
                        break;
                    case Err(var message):
                        checksum += message.Length;
                        break;
                }
            }

            return checksum;
        }
    }

    internal static class Strings
    {
        internal static long Run(int iterations)
        {
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                string name = "frog" + (index % 1000).ToString(CultureInfo.InvariantCulture);
                string label = $"{name}:{index % 7}";
                checksum += label.Length;
                if (label.Contains('7'))
                    checksum += 1;
            }

            return checksum;
        }
    }

    internal static class StringBuild
    {
        /// <remarks>
        /// Concatenation, not a <see cref="System.Text.StringBuilder"/>: Froglet has no builder, so the
        /// program is "a new string one character longer, every iteration", and C# is measured doing that.
        /// </remarks>
        internal static long Run(int iterations)
        {
            long checksum = 0;
            string line = "";
            for (long index = 0; index < iterations; index++)
            {
                line = line + (index % 10).ToString(CultureInfo.InvariantCulture);
                if (line.Length >= 64)
                {
                    checksum += line.IndexOf('9') + line.Length;
                    line = "";
                }
            }

            return checksum + line.Length;
        }
    }

    internal static class Text
    {
        internal static long Run(int iterations)
        {
            const string sentence = "  The quick frog jumps over the lazy toad  ";
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                string trimmed = sentence.Trim();
                string word = trimmed.Substring((int)(index % 20), 5);
                string upper = word.ToUpperInvariant();
                string swapped = trimmed.Replace("frog", "newt", StringComparison.Ordinal);
                checksum += upper.Length + swapped.IndexOf("newt", StringComparison.Ordinal);
                if (trimmed.StartsWith("The", StringComparison.Ordinal))
                    checksum += 1;
                if (upper.EndsWith('O'))
                    checksum += 2;
            }

            return checksum;
        }
    }

    internal static class MapInt
    {
        internal static long Run(int iterations)
        {
            Dictionary<long, long> counts = [];
            for (long index = 0; index < iterations; index++)
            {
                long key = index * 7 % 1024;
                if (counts.ContainsKey(key))
                    counts[key] = counts[key] + 1;
                else
                    counts[key] = 1;
            }

            long checksum = 0;
            foreach ((long key, long count) in counts)
                checksum += key * count;
            return checksum + counts.Count;
        }
    }

    internal static class MapString
    {
        internal static long Run(int iterations)
        {
            Dictionary<string, long> totals = [];
            for (long index = 0; index < iterations; index++)
            {
                string key = "k" + (index % 256).ToString(CultureInfo.InvariantCulture);
                if (totals.ContainsKey(key))
                    totals[key] = totals[key] + index % 7;
                else
                    totals[key] = index % 7;
            }

            long checksum = 0;
            foreach ((string key, long total) in totals)
                checksum += total * key.Length;
            return checksum + totals.Count;
        }
    }

    internal static class DequeBothEnds
    {
        // .NET has no double-ended queue, so this is the ring buffer a C# programmer would write for one.
        private sealed class Ring
        {
            private long[] _items = new long[4];
            private int _head;

            public int Count { get; private set; }

            public void PushBack(long value)
            {
                Grow();
                _items[(_head + Count) & (_items.Length - 1)] = value;
                Count++;
            }

            public void PushFront(long value)
            {
                Grow();
                _head = (_head - 1) & (_items.Length - 1);
                _items[_head] = value;
                Count++;
            }

            public long PopFront()
            {
                long value = _items[_head];
                _head = (_head + 1) & (_items.Length - 1);
                Count--;
                return value;
            }

            public long PopBack()
            {
                Count--;
                return _items[(_head + Count) & (_items.Length - 1)];
            }

            private void Grow()
            {
                if (Count < _items.Length)
                    return;
                long[] grown = new long[_items.Length * 2];
                for (int index = 0; index < Count; index++)
                    grown[index] = _items[(_head + index) & (_items.Length - 1)];
                _items = grown;
                _head = 0;
            }
        }

        internal static long Run(int iterations)
        {
            Ring queue = new();
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                queue.PushBack(index);
                if (index % 3 == 0)
                    queue.PushFront(index * 2);
                if (queue.Count > 64)
                    checksum += queue.PopFront() - queue.PopBack() % 7;
            }
            while (queue.Count > 0)
                checksum += queue.PopFront();
            return checksum;
        }
    }

    internal static class PriorityQueueTies
    {
        internal static long Run(int iterations)
        {
            // Ties pop first in first out in Froglet, so the priority carries a sequence number here too.
            PriorityQueue<long, (double Priority, long Sequence)> queue = new();
            long sequence = 0;
            long checksum = 0;
            long seed = 12345;
            for (long index = 0; index < iterations; index++)
            {
                seed = (seed * 1103515245 + 12345) % 2147483648;
                queue.Enqueue(index, (seed % 1000, sequence++));
                if (queue.Count > 128)
                    checksum += queue.Dequeue();
            }
            while (queue.Count > 0)
                checksum += queue.Dequeue() % 1000;
            return checksum;
        }
    }

    internal static class SetInt
    {
        internal static long Run(int iterations)
        {
            HashSet<long> seen = [];
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                long value = index * 7919 % 4096;
                if (seen.Add(value))
                    checksum += value;
                if (seen.Contains(value / 2))
                    checksum += 1;
                if (index % 5 == 0)
                    seen.Remove(index * 31 % 4096);
            }
            foreach (long value in seen)
                checksum += value;
            return checksum + seen.Count;
        }
    }

    internal static class SortedMapInt
    {
        internal static long Run(int iterations)
        {
            // .NET's ordered map is a red-black tree; its floor is GetViewBetween's Max, an O(log n) view.
            SortedDictionary<long, long> scores = [];
            SortedSet<long> keys = [];
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                long key = index * 7919 % 4096;
                scores[key] = index;
                keys.Add(key);
                checksum += scores.TryGetValue(index * 31 % 4096, out long read) ? read : 0;
                long probe = index * 13 % 4096;
                checksum += keys.Count > 0 && keys.Min <= probe ? keys.GetViewBetween(keys.Min, probe).Max : -1;
                if (index % 3 == 0)
                {
                    long removed = index * 17 % 4096;
                    scores.Remove(removed);
                    keys.Remove(removed);
                }
            }
            foreach ((long key, long value) in scores)
                checksum += key * value;
            return checksum;
        }
    }

    internal static class PersistentListInt
    {
        internal static long Run(int iterations)
        {
            System.Collections.Immutable.ImmutableList<long> current = System.Collections.Immutable.ImmutableList<long>.Empty;
            for (long index = 0; index < 4096; index++)
                current = current.Add(index);
            System.Collections.Immutable.ImmutableList<long> saved = current;
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                int position = (int)(index * 7919 % 4096);
                current = current.SetItem(position, index);
                checksum += current[(int)(index * 31 % 4096)] + saved[position];
                if (index % 64 == 0)
                    saved = current;
            }
            return checksum + current.Count;
        }
    }

    internal static class PersistentMapInt
    {
        internal static long Run(int iterations)
        {
            System.Collections.Immutable.ImmutableDictionary<long, long> current =
                System.Collections.Immutable.ImmutableDictionary<long, long>.Empty;
            System.Collections.Immutable.ImmutableDictionary<long, long> saved = current;
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                long key = index * 7919 % 2048;
                current = current.SetItem(key, index);
                checksum += current.TryGetValue(index * 31 % 2048, out long read) ? read : 0;
                checksum += saved.TryGetValue(key, out long old) ? old : 0;
                if (index % 4 == 0)
                    current = current.Remove(index * 13 % 2048);
                if (index % 64 == 0)
                    saved = current;
            }
            return checksum + current.Count;
        }
    }

    internal static class SlotMapInt
    {
        // .NET has no slot map; this is the one a C# programmer writes for entities.
        private sealed class Slots
        {
            private long[] _values = new long[4];
            private int[] _slotOfValue = new int[4];
            private uint[] _generations = new uint[4];
            private int[] _dense = new int[4];
            private int[] _nextFree = new int[4];
            private int _slotCount;
            private int _freeHead = -1;

            public int Count { get; private set; }

            public long Insert(long value)
            {
                if (Count == _values.Length)
                {
                    Array.Resize(ref _values, _values.Length * 2);
                    Array.Resize(ref _slotOfValue, _slotOfValue.Length * 2);
                }
                int slot;
                if (_freeHead >= 0)
                {
                    slot = _freeHead;
                    _freeHead = _nextFree[slot];
                }
                else
                {
                    if (_slotCount == _generations.Length)
                    {
                        Array.Resize(ref _generations, _generations.Length * 2);
                        Array.Resize(ref _dense, _dense.Length * 2);
                        Array.Resize(ref _nextFree, _nextFree.Length * 2);
                    }
                    slot = _slotCount++;
                    _generations[slot] = 1;
                }
                _values[Count] = value;
                _slotOfValue[Count] = slot;
                _dense[slot] = Count;
                Count++;
                return (long)((ulong)_generations[slot] << 32 | (uint)slot);
            }

            public bool TryGet(long handle, out long value)
            {
                int slot = (int)(handle & 0xFFFFFFFF);
                value = 0;
                if (handle <= 0 || (uint)slot >= (uint)_slotCount || _generations[slot] != (uint)((ulong)handle >> 32) ||
                    _dense[slot] < 0)
                    return false;
                value = _values[_dense[slot]];
                return true;
            }

            public void Remove(long handle)
            {
                int slot = (int)(handle & 0xFFFFFFFF);
                if (handle <= 0 || (uint)slot >= (uint)_slotCount || _generations[slot] != (uint)((ulong)handle >> 32) ||
                    _dense[slot] < 0)
                    return;
                int position = _dense[slot];
                int last = --Count;
                if (position != last)
                {
                    _values[position] = _values[last];
                    int moved = _slotOfValue[last];
                    _slotOfValue[position] = moved;
                    _dense[moved] = position;
                }
                _generations[slot]++;
                _dense[slot] = -1;
                _nextFree[slot] = _freeHead;
                _freeHead = slot;
            }

            public long Sum()
            {
                long sum = 0;
                for (int position = 0; position < Count; position++)
                    sum += _values[position];
                return sum;
            }
        }

        internal static long Run(int iterations)
        {
            Slots slots = new();
            List<long> handles = [];
            int oldest = 0;
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                handles.Add(slots.Insert(index));
                long probe = handles[(int)(index * 7 % handles.Count)];
                if (slots.TryGet(probe, out long value))
                    checksum += value;
                if (slots.Count > 1024)
                    slots.Remove(handles[oldest++]);
            }
            return checksum + slots.Sum() + slots.Count;
        }
    }

    internal static class FloatMath
    {
        internal static double Run(int iterations)
        {
            double x = 1.0;
            double v = 0.0;
            double energy = 0.0;
            double dt = 0.0078125;
            for (long index = 0; index < iterations; index++)
            {
                double force = 0.0 - x / (1.0 + x * x);
                v = v + force * dt;
                x = x + v * dt;
                energy = energy + (v * v + x * x) * 0.5;
            }

            return energy + x;
        }
    }

    internal static class Widths
    {
        /// <remarks>
        /// C# promotes the narrow operands to <see cref="int"/> as Froglet promotes them to at least 32 bits,
        /// and the explicit casts back are the narrowing Froglet range-checks; every value here fits.
        /// </remarks>
        internal static long Run(int iterations)
        {
            int accumulator = 0;
            byte small = 0;
            ushort medium = 0;
            uint large = 0;
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                small = (byte)((small + 7) % 251);
                medium = (ushort)((medium + small * 3) % 65000);
                large = (uint)((large + medium) % 4_000_000_000u);
                accumulator = accumulator + medium - 32000;
                if (accumulator > 1_000_000 || accumulator < -1_000_000)
                {
                    checksum += accumulator;
                    accumulator = 0;
                }
            }

            return checksum + accumulator + small + medium + large;
        }
    }

    internal static class Nested
    {
        private sealed record Vec(long X, long Y);

        private sealed record Body(Vec Position, Vec Velocity, long Mass);

        private static Body Advance(Body body)
        {
            Vec position = body.Position;
            return body with { Position = new Vec(position.X + body.Velocity.X, position.Y + body.Velocity.Y) };
        }

        internal static long Run(int iterations)
        {
            Body body = new(new Vec(0, 0), new Vec(3, -2), 5);
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                body = Advance(body);
                if (body.Position.X > 1000)
                    body = body with { Velocity = new Vec(-3, body.Velocity.Y) };
                if (body.Position.X < 0)
                    body = body with { Velocity = new Vec(3, body.Velocity.Y) };
                if (body.Position.Y < -1000)
                    body = body with { Velocity = new Vec(body.Velocity.X, 2) };
                if (body.Position.Y > 0)
                    body = body with { Velocity = new Vec(body.Velocity.X, -2) };
                checksum += body.Position.X + body.Mass;
            }

            return checksum + body.Position.Y;
        }
    }

    internal static class RecordList
    {
        private sealed record Item(long Id, long Price, long Quantity);

        internal static long Run(int iterations)
        {
            long checksum = 0;
            long passes = iterations / 256;
            for (long pass = 0; pass < passes; pass++)
            {
                List<Item> items = [];
                for (long index = 0; index < 256; index++)
                    items.Add(new Item(index, (index * 37 + pass) % 101, index % 5));

                long total = 0;
                long best = 0;
                foreach (Item item in items)
                {
                    total += item.Price * item.Quantity;
                    if (item.Price > best)
                        best = item.Price;
                }

                checksum += total + best;
            }

            return checksum;
        }
    }

    internal static class Sort
    {
        private static int Partition(List<long> values, int low, int high)
        {
            long pivot = values[high];
            int i = low;
            for (int j = low; j < high; j++)
            {
                if (values[j] < pivot)
                {
                    (values[i], values[j]) = (values[j], values[i]);
                    i += 1;
                }
            }

            (values[i], values[high]) = (values[high], values[i]);
            return i;
        }

        private static void Quicksort(List<long> values, int low, int high)
        {
            if (low < high)
            {
                int middle = Partition(values, low, high);
                Quicksort(values, low, middle - 1);
                Quicksort(values, middle + 1, high);
            }
        }

        /// <remarks>
        /// The same Lomuto quicksort, not <see cref="List{T}.Sort()"/>: Froglet has no sort, so the program is
        /// the algorithm, and a different algorithm would be a different program.
        /// </remarks>
        internal static long Run(int iterations)
        {
            List<long> values = [];
            long seed = 12345;
            for (long index = 0; index < iterations; index++)
            {
                seed = (seed * 1103515245 + 12345) % 2147483648;
                values.Add(seed % 100000);
            }

            Quicksort(values, 0, values.Count - 1);
            long checksum = 0;
            for (int position = 0; position < values.Count; position++)
                checksum += values[position] * (position % 7 + 1);
            return checksum;
        }
    }

    internal static class Control
    {
        internal static long Run(int iterations)
        {
            long checksum = 0;
            for (long i = 0; i < iterations; i++)
            {
                if (i % 11 == 0)
                    continue;
                long bucket = (i % 4) switch
                {
                    0 => 3,
                    1 => 5,
                    2 => 7,
                    _ => 11
                };
                checksum += i % 2 == 0 ? bucket : 0 - bucket;
                for (long j = 0; j < 10; j += 3)
                {
                    if (j > 6)
                        break;
                    checksum += j;
                }
            }

            return checksum;
        }
    }

    internal static class Structs
    {
        private struct Vec2
        {
            public long X;
            public long Y;

            public void Translate(long dx, long dy)
            {
                X += dx;
                Y += dy;
            }
        }

        private static Vec2 Moved(Vec2 value)
        {
            value.Translate(1, 2);
            return value;
        }

        internal static long Run(int iterations)
        {
            Vec2 position = default;
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                Vec2 copy = position;
                copy.Translate(index % 3, 1);
                position = Moved(copy);
                if (position.X > 10000)
                    position.X = 0;
                if (position.Y > 10000)
                    position.Y = 0;
                checksum += position.X + position.Y;
            }

            return checksum;
        }
    }

    internal static class Optional
    {
        private static long? Lookup(long index) => index % 3 == 0 ? null : index % 97;

        internal static long Run(int iterations)
        {
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                long? found = Lookup(index);
                checksum += found ?? 5;
                if (found != null)
                    checksum += 1;
            }

            return checksum;
        }
    }

    internal static class Refs
    {
        private static void Bump(ref long value, long amount) => value += amount;

        internal static long Run(int iterations)
        {
            long total = 0;
            long count = 0;
            for (long index = 0; index < iterations; index++)
            {
                Bump(ref total, index % 97);
                Bump(ref count, 1);
            }

            return total + count;
        }
    }

    internal static class Exceptions
    {
        private sealed class BadValueException(string code, string message) : Exception(message)
        {
            public string Code { get; } = code;
        }

        private static long Check(long value)
        {
            if (value % 50 == 0)
                throw new BadValueException("BAD_VALUE", "value is a multiple of fifty");
            return value * 2;
        }

        internal static long Run(int iterations)
        {
            long checksum = 0;
            for (long index = 0; index < iterations; index++)
            {
                try
                {
                    checksum += Check(index % 1000);
                }
                catch (BadValueException error)
                {
                    if (error.Code == "BAD_VALUE")
                        checksum += 9;
                }
            }

            return checksum;
        }
    }

    internal static class Slices
    {
        internal static long Run(int iterations)
        {
            List<long> values = [];
            for (long index = 0; index < 64; index++)
                values.Add(index * 3 % 17);

            long checksum = 0;
            for (long pass = 0; pass < iterations; pass++)
            {
                int start = (int)(pass % 16);
                List<long> window = values[start..(start + 32)];
                checksum += window[0] + window[^1] + window.Count;
            }

            return checksum;
        }
    }

    internal static class Units
    {
        /// <remarks>
        /// A Duration and an Angle are erased to a double of seconds and of radians, and the literals are
        /// normalised as the lexer normalises them, so the constants carry the same bits.
        /// </remarks>
        internal static long Run(int iterations)
        {
            double elapsed = 0 / 1000d;
            double step = 16 / 1000d;
            double heading = 0 * (Math.PI / 180d);
            const double second = 1.0;
            double threeDegrees = 3 * (Math.PI / 180d);
            double fullTurn = 360 * (Math.PI / 180d);
            long ticks = 0;
            long turns = 0;
            for (long index = 0; index < iterations; index++)
            {
                elapsed = elapsed + step;
                heading = heading + threeDegrees;
                if (elapsed >= second)
                {
                    ticks += 1;
                    elapsed = elapsed - second;
                }

                if (heading >= fullTurn)
                {
                    turns += 1;
                    heading = heading - fullTurn;
                }
            }

            return ticks * 1000 + turns;
        }
    }

    internal static class Ecs
    {
        private sealed record Position(double X, double Y);

        private sealed record Velocity(double Dx, double Dy);

        private sealed record Lifetime(long Frames);

        private sealed class Column
        {
            internal readonly List<long> Members = [];
            internal readonly List<long> Positions = [];

            internal bool Holds(long index) => index < Positions.Count && Positions[(int)index] != 0;

            internal void Insert(long index)
            {
                while (Positions.Count <= index)
                    Positions.Add(0);
                if (Positions[(int)index] != 0)
                    return;
                Members.Add(index);
                Positions[(int)index] = Members.Count;
            }

            internal void Erase(long index)
            {
                if (!Holds(index))
                    return;
                int at = (int)Positions[(int)index] - 1;
                long moved = Members[^1];
                Members.RemoveAt(Members.Count - 1);
                if (moved != index)
                {
                    Members[at] = moved;
                    Positions[(int)moved] = at + 1;
                }
                Positions[(int)index] = 0;
            }
        }

        private sealed class Swarm
        {
            internal readonly List<long> Generations = [];
            internal readonly List<bool> Living = [];
            internal readonly List<long> Vacant = [];
            internal readonly List<Position> Positions = [];
            internal readonly List<Velocity> Velocities = [];
            internal readonly List<Lifetime> Lifetimes = [];
            internal readonly Column Placed = new(), Moving = new(), Mortal = new();
            internal readonly Column[] Columns;
            internal long Capacity, Population, Seed = 2026, Spawned, Expired;

            internal Swarm() => Columns = [Placed, Moving, Mortal];

            private bool IsAlive(long index, long generation) =>
                index >= 0 && index < Capacity && Living[(int)index] && Generations[(int)index] == generation;

            private long Spawn()
            {
                long index;
                if (Vacant.Count > 0)
                {
                    index = Vacant[^1];
                    Vacant.RemoveAt(Vacant.Count - 1);
                    Living[(int)index] = true;
                }
                else
                {
                    index = Capacity++;
                    Generations.Add(1);
                    Living.Add(true);
                    while (Positions.Count < Capacity)
                    {
                        Positions.Add(new Position(0, 0));
                        Velocities.Add(new Velocity(0, 0));
                        Lifetimes.Add(new Lifetime(0));
                    }
                }
                Population++;
                return index;
            }

            internal void Despawn(long index, long generation)
            {
                if (!IsAlive(index, generation))
                    return;
                foreach (Column column in Columns)
                    column.Erase(index);
                Generations[(int)index]++;
                Living[(int)index] = false;
                Vacant.Add(index);
                Population--;
            }

            private long Random(long bound)
            {
                Seed = (Seed * 1103515245 + 12345) % 2147483648;
                return Seed / 65536 % bound;
            }

            internal void Launch()
            {
                long row = Spawn();
                long generation = Generations[(int)row];
                Positions[(int)row] = new Position(Random(1024), Random(1024));
                Velocities[(int)row] = new Velocity(Random(129) - 64, Random(129) - 64);
                Lifetimes[(int)row] = new Lifetime(8 + Random(48));
                foreach (Column column in Columns)
                {
                    if (IsAlive(row, generation))
                        column.Insert(row);
                }
                Spawned++;
            }
        }

        private sealed class Query(Column[] columns)
        {
            private readonly List<long> _rows = [];

            internal List<long> Begin()
            {
                _rows.Clear();
                Column walked = columns[0];
                foreach (Column column in columns)
                {
                    if (column.Members.Count < walked.Members.Count)
                        walked = column;
                }
                foreach (long index in walked.Members)
                {
                    if (Matches(walked, index))
                        _rows.Add(index);
                }
                return _rows;
            }

            private bool Matches(Column walked, long index)
            {
                foreach (Column column in columns)
                {
                    if (column != walked && !column.Holds(index))
                        return false;
                }
                return true;
            }
        }

        private interface ISystem
        {
            void Run();
        }

        private sealed class Spawner(Swarm swarm, long size) : ISystem
        {
            public void Run()
            {
                while (swarm.Population < size)
                    swarm.Launch();
            }
        }

        private sealed class Movement(Swarm swarm) : ISystem
        {
            private readonly Query _moving = new([swarm.Placed, swarm.Moving]);

            public void Run()
            {
                const double step = 0.015625;
                foreach (long index in _moving.Begin())
                {
                    int row = (int)index;
                    Position p = swarm.Positions[row];
                    Velocity v = swarm.Velocities[row];
                    double x = p.X + v.Dx * step, y = p.Y + v.Dy * step, dx = v.Dx, dy = v.Dy;
                    if (x < 0)
                    {
                        x = -x;
                        dx = -dx;
                    }
                    else if (x >= 1024)
                    {
                        x = 2047 - x;
                        dx = -dx;
                    }
                    if (y < 0)
                    {
                        y = -y;
                        dy = -dy;
                    }
                    else if (y >= 1024)
                    {
                        y = 2047 - y;
                        dy = -dy;
                    }
                    swarm.Positions[row] = new Position(x, y);
                    if (dx != v.Dx || dy != v.Dy) // NOSONAR: a bounce negates the velocity exactly; only then is it written back
                        swarm.Velocities[row] = new Velocity(dx, dy);
                }
            }
        }

        private sealed class Aging(Swarm swarm) : ISystem
        {
            private readonly Query _aging = new([swarm.Mortal]);

            public void Run()
            {
                foreach (long index in _aging.Begin())
                {
                    int row = (int)index;
                    long left = swarm.Lifetimes[row].Frames - 1;
                    if (left <= 0)
                    {
                        swarm.Despawn(row, swarm.Generations[row]);
                        swarm.Expired++;
                    }
                    else
                    {
                        swarm.Lifetimes[row] = new Lifetime(left);
                    }
                }
            }
        }

        internal static long Run(int iterations)
        {
            Swarm swarm = new();
            List<ISystem> schedule = [new Spawner(swarm, 256), new Movement(swarm), new Aging(swarm)];
            for (int frame = 0; frame < iterations; frame++)
            {
                foreach (ISystem system in schedule)
                    system.Run();
            }

            long quadrant = 0;
            foreach (long index in swarm.Placed.Members)
            {
                Position p = swarm.Positions[(int)index];
                if (p.X < 512 && p.Y < 512)
                    quadrant++;
            }
            return swarm.Spawned * 1000000 + swarm.Expired * 1000 + quadrant;
        }
    }
}
