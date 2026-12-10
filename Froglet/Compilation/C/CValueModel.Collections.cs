using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Runtime;

namespace Froglet.Compilation.C;

/// <summary>
/// How the collections beside List and Map are held natively: each instance type is a counted cell behind a
/// <c>FrogletValue</c> of its own kind, whose elements are stored by type. The runtime half is
/// <c>froglet-rt-collections.h</c>.
/// </summary>
/// <remarks>
/// <para>
/// An element is stored exactly as a List of the same element type stores it, and its layout is that List's
/// <c>FrogletListDef</c>: a <c>Deque&lt;Int&gt;</c> holds <c>int64_t</c>s, a <c>PriorityQueue&lt;Job&gt;</c> the
/// value struct of a record of scalars, a <c>Deque&lt;String&gt;</c> counted values. A Set's elements are a Map's
/// keys, with the Map's rules for which keys have a representation.
/// </para>
/// <para>
/// A collection type the runtime has no layout for — the bare gradual form, an element of type Any — has no C
/// type here, and a function that uses one is refused rather than emitted with dynamic elements the
/// interpreter would hold differently.
/// </para>
/// </remarks>
internal static partial class CValueModel
{
    /// <summary>
    /// The native layout of one collection instance type: its kind, the static definition its cells point at,
    /// how its elements are stored, and — for a Set — its keys.
    /// </summary>
    internal sealed record CollectionLayout(
        string Collection,
        string KindName,
        string TypeName,
        string DefinitionName,
        ListElement? Element,
        MapLayout? Keys)
    {
        internal bool IsDeque => Collection == FletTypeFacts.Deque;

        internal bool IsQueue => Collection == FletTypeFacts.PriorityQueue;

        internal bool IsSet => Collection == FletTypeFacts.Set;

        /// <summary>A SortedSet or a SortedMap: a B+tree whose keys are <see cref="Keys"/>.</summary>
        internal bool IsSorted => Collection is FletTypeFacts.SortedSet or FletTypeFacts.SortedMap;

        internal bool IsSortedMap => Collection == FletTypeFacts.SortedMap;

        internal bool IsPersistentList => Collection == FletTypeFacts.PersistentList;

        internal bool IsPersistentMap => Collection == FletTypeFacts.PersistentMap;

        internal bool IsSlotMap => Collection == FletTypeFacts.SlotMap;

        /// <summary>An immutable value: shared nodes, structural equality, a version that never moves.</summary>
        internal bool IsPersistent => IsPersistentList || IsPersistentMap;

        /// <summary>The struct a PriorityQueue's entries are, its priority and sequence first.</summary>
        internal string EntryName => DefinitionName + "_entry";

        /// <summary>The C type a cell of this kind is read through.</summary>
        internal string CellType => Collection switch
        {
            FletTypeFacts.Deque => "FrogletDeque",
            FletTypeFacts.PriorityQueue => "FrogletPriorityQueue",
            FletTypeFacts.SortedSet or FletTypeFacts.SortedMap => "FrogletSortedTree",
            FletTypeFacts.PersistentList => "FrogletPersistentList",
            FletTypeFacts.PersistentMap => "FrogletPersistentMap",
            FletTypeFacts.SlotMap => "FrogletSlotMap",
            _ => "FrogletMap"
        };

        /// <summary>The runtime's accessor from a value to its cell.</summary>
        internal string CellAccessor => Collection switch
        {
            FletTypeFacts.Deque => "froglet_as_deque",
            FletTypeFacts.PriorityQueue => "froglet_as_queue",
            FletTypeFacts.SortedSet or FletTypeFacts.SortedMap => "froglet_as_sorted",
            FletTypeFacts.PersistentList => "froglet_as_vector",
            FletTypeFacts.PersistentMap => "froglet_as_champ",
            FletTypeFacts.SlotMap => "froglet_as_slots",
            _ => "froglet_as_map"
        };
    }

    /// <summary>
    /// The layout of a collection instance type, or null when the runtime has none for it: the bare form, a
    /// nullable one, or an element the native List or Map could not hold either.
    /// </summary>
    internal static CollectionLayout? TryGetCollectionLayout(BytecodeModule module, string? typeName)
    {
        if (string.IsNullOrEmpty(typeName) || typeName.EndsWith('?'))
            return null;
        if (FletTypeFacts.TryGetKeyedCollectionType(typeName, out string keyed, out string key, out string value) &&
            typeName != keyed)
        {
            return keyed switch
            {
                FletTypeFacts.SortedMap => TryGetSortedLayout(module, typeName, key, value),
                FletTypeFacts.PersistentMap => TryGetPersistentMapLayout(module, typeName, key, value),
                _ => null
            };
        }
        if (!FletTypeFacts.TryGetElementCollectionType(typeName, out string collection, out string element))
            return null;
        if (typeName == collection)
        {
            // The gradual form (`Deque`, as std.sync's Channel holds its items): its elements are any value,
            // held as the gradual List holds them. A Set or a SortedSet of any value has no hashing or order
            // natively yet.
            if (collection is not (FletTypeFacts.Deque or FletTypeFacts.PriorityQueue or FletTypeFacts.PersistentList
                    or FletTypeFacts.SlotMap))
                return null;
            element = FletTypeFacts.Any + "?";
        }

        switch (collection)
        {
            case FletTypeFacts.Deque:
            {
                if (TryGetListElement(module, FletTypeFacts.MakeListType(element)) is not { } stored)
                    return null;
                return new CollectionLayout(collection, "FROGLET_DEQUE", typeName, stored.DefinitionName, stored, null);
            }
            case FletTypeFacts.PriorityQueue:
            {
                if (TryGetListElement(module, FletTypeFacts.MakeListType(element)) is not { } stored)
                    return null;
                string name = "flet_queue_" + stored.DefinitionName["flet_list_".Length..];
                return new CollectionLayout(collection, "FROGLET_PRIORITY_QUEUE", typeName, name, stored, null);
            }
            case FletTypeFacts.Set:
            {
                // A Set's elements are a Map's keys: the same representations, the same hashing and equality.
                if (TryGetMapLayout(module, $"Map<{element}, {FletTypeFacts.Int}>") is not { } map || map.AnyValues)
                    return null;
                string name = $"flet_set_{map.KeySuffix}";
                MapLayout keys = map with { DefinitionName = name, DisplayName = typeName, NoValues = true };
                return new CollectionLayout(collection, "FROGLET_SET", typeName, name, null, keys);
            }
            case FletTypeFacts.SortedSet:
                return TryGetSortedLayout(module, typeName, element, null);
            case FletTypeFacts.PersistentList or FletTypeFacts.SlotMap:
            {
                if (TryGetListElement(module, FletTypeFacts.MakeListType(element)) is not { } stored)
                    return null;
                string kind = collection == FletTypeFacts.SlotMap ? "FROGLET_SLOT_MAP" : "FROGLET_PERSISTENT_LIST";
                return new CollectionLayout(collection, kind, typeName, stored.DefinitionName, stored, null);
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// A PersistentMap's layout: Int or String keys — hashed exactly as the virtual machine hashes them, since the hash
    /// decides the iteration order — and a map's values.
    /// </summary>
    private static CollectionLayout? TryGetPersistentMapLayout(BytecodeModule module, string typeName, string key,
        string value)
    {
        if (key != FletTypeFacts.String && TryGetDynamicScalarType(module, key) != "int64_t")
            return null;
        if (TryGetMapLayout(module, $"Map<{key}, {value}>") is not { } map || map.AnyKeys)
            return null;
        string valueCode = map.AnyValues ? "any" : map.ValueCType switch
        {
            "int64_t" => "i64",
            "double" => "f64",
            "bool" => "bool",
            _ => "text"
        };
        string name = $"flet_champ_{(map.TextKeys ? "text" : "i64")}_{valueCode}";
        return new CollectionLayout(FletTypeFacts.PersistentMap, "FROGLET_PERSISTENT_MAP", typeName, name, null,
            map with { DefinitionName = name, DisplayName = typeName });
    }

    /// <summary>
    /// A SortedSet's or a SortedMap's layout: keys that are Ints, Floats or Strings — numbers and Strings being the two
    /// families the virtual machine orders — and a map's values. Null for any other key.
    /// </summary>
    /// <remarks>
    /// A Float key is a double, ordered as <c>double.CompareTo</c> orders it (FletKeyOrder: -0.0 and 0.0 are one key).
    /// The virtual machine can keep an Int in a Float-typed slot, where it orders exactly against Floats; natively a
    /// Float-typed value is a double everywhere — locals, fields, list elements, as in typed IL — so a key is too, and
    /// the two differ only for an Int above 2^53 stored as a Float key. NaN is never a key: storing one fails with the
    /// virtual machine's FLET2508, and looking one up finds nothing (CFunctionEmitter.SortedCollections.cs).
    /// </remarks>
    private static CollectionLayout? TryGetSortedLayout(BytecodeModule module, string typeName, string key, string? value)
    {
        string? keyScalar = key == FletTypeFacts.String ? null : TryGetDynamicScalarType(module, key);
        bool floatKeys = keyScalar == "double";
        if (key != FletTypeFacts.String && keyScalar is not ("int64_t" or "double"))
            return null;
        // The values' representation is a Map's; a Float key, which no hash Map holds by type, takes an Int key's
        // place in that layout and is then given its own C type.
        string layoutKey = floatKeys ? FletTypeFacts.Int : key;
        if (TryGetMapLayout(module, $"Map<{layoutKey}, {value ?? FletTypeFacts.Int}>") is not { } map || map.AnyKeys)
            return null;
        if (floatKeys)
        {
            if (!TypedBytecodeLowerer.TryMapType(FletTypeFacts.Float, out IlValueType floatType))
                return null;
            map = map with { KeyCType = "double", KeyType = floatType };
        }
        string keyCode = map.TextKeys ? "text" : floatKeys ? "f64" : "i64";
        if (value is null)
        {
            string setName = $"flet_sortedset_{keyCode}";
            return new CollectionLayout(FletTypeFacts.SortedSet, "FROGLET_SORTED_SET", typeName, setName, null,
                map with { DefinitionName = setName, DisplayName = typeName, NoValues = true });
        }
        string valueCode = map.AnyValues ? "any" : map.ValueCType switch
        {
            "int64_t" => "i64",
            "double" => "f64",
            "bool" => "bool",
            _ => "text"
        };
        string name = $"flet_sorted_{keyCode}_{valueCode}";
        return new CollectionLayout(FletTypeFacts.SortedMap, "FROGLET_SORTED_MAP", typeName, name, null,
            map with { DefinitionName = name, DisplayName = typeName });
    }

    /// <summary>
    /// The static data a collection layout needs beside the element's List definition, by C name: a queue's
    /// entry struct and definition, a set's entry struct and map definition.
    /// </summary>
    internal static IEnumerable<(string Name, string Text)> RenderCollectionDefinitions(CollectionLayout layout)
    {
        if (layout.IsQueue)
        {
            string item = layout.Element!.CType;
            string display = layout.TypeName.Replace("\"", "\\\"", StringComparison.Ordinal);
            yield return (layout.DefinitionName,
                $"typedef struct {layout.EntryName} {{ double priority; int64_t sequence; {item} item; }} {layout.EntryName};\n" +
                $"FROGLET_MAYBE_UNUSED static const FrogletQueueDef {layout.DefinitionName} = {{ \"{display}\", " +
                $"&{layout.Element.DefinitionName}, (uint16_t)sizeof({layout.EntryName}), " +
                $"(uint16_t)offsetof({layout.EntryName}, item) }};");
        }
        else if (layout.IsSet)
        {
            yield return (layout.DefinitionName, RenderMapDefinition(layout.Keys!));
        }
        else if (layout.IsPersistentMap)
        {
            MapLayout keys = layout.Keys!;
            string display = layout.TypeName.Replace("\"", "\\\"", StringComparison.Ordinal);
            yield return (layout.DefinitionName,
                $"typedef struct {layout.EntryName} {{ {keys.KeyCType} key; {keys.ValueCType} value; }} {layout.EntryName};\n" +
                $"FROGLET_MAYBE_UNUSED static const FrogletChampDef {layout.DefinitionName} = {{ \"{display}\", " +
                $"{keys.KeyKind}, {keys.ValueKind}, (uint16_t)sizeof({layout.EntryName}), " +
                $"(uint16_t)offsetof({layout.EntryName}, key), (uint16_t)offsetof({layout.EntryName}, value) }};");
        }
        else if (layout.IsSorted)
        {
            MapLayout keys = layout.Keys!;
            string display = layout.TypeName.Replace("\"", "\\\"", StringComparison.Ordinal);
            string valueKind = keys.NoValues ? "FROGLET_NULL" : keys.ValueKind;
            string valueSize = keys.NoValues ? "0" : $"(uint16_t)sizeof({keys.ValueCType})";
            yield return (layout.DefinitionName,
                $"FROGLET_MAYBE_UNUSED static const FrogletSortedDef {layout.DefinitionName} = {{ \"{display}\", " +
                $"{keys.KeyKind}, {valueKind}, (uint16_t)sizeof({keys.KeyCType}), {valueSize} }};");
        }
    }

    /// <summary>The C type of a collection's static definition, for a forward declaration of it.</summary>
    internal static string CollectionDefinitionType(CollectionLayout layout) => layout.Collection switch
    {
        FletTypeFacts.Deque => "FrogletListDef",
        FletTypeFacts.PriorityQueue => "FrogletQueueDef",
        FletTypeFacts.SortedSet or FletTypeFacts.SortedMap => "FrogletSortedDef",
        FletTypeFacts.PersistentList or FletTypeFacts.SlotMap => "FrogletListDef",
        FletTypeFacts.PersistentMap => "FrogletChampDef",
        _ => "FrogletMapDef"
    };

    /// <summary>
    /// A field contract naming a collection instance, as a check table entry: the kind and the definition, so a
    /// collection laid out for another instance type fails the contract rather than being misread.
    /// </summary>
    internal static string RenderCollectionCheck(CollectionLayout layout, bool nullable) =>
        $"{{ FROGLET_CHECK_COLLECTION, {layout.KindName}, {(nullable ? "true" : "false")}, " +
        $"(const FrogletRecordDef *)(const void *)&{layout.DefinitionName} }}";

    /// <summary>Forward declarations of the definitions the check tables name, which render before them.</summary>
    internal static string RenderCollectionForwardDeclarations(IEnumerable<CollectionLayout> layouts)
    {
        StringBuilder builder = new();
        foreach (CollectionLayout layout in layouts.DistinctBy(layout => layout.DefinitionName)
                     .OrderBy(layout => layout.DefinitionName, StringComparer.Ordinal))
        {
            builder.Append("static const ").Append(CollectionDefinitionType(layout)).Append(' ')
                .Append(layout.DefinitionName).AppendLine(";");
        }
        if (builder.Length > 0)
            builder.AppendLine();
        return builder.ToString();
    }
}
