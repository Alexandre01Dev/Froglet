using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

namespace Froglet.Syntax;

/// <summary>
/// Derives a node's child nodes from the properties it declares.
/// </summary>
/// <remarks>
/// Reflection runs once per node type; afterwards each child is read through a compiled
/// accessor list. That keeps the walk cheap enough for a language server to run it on every
/// keystroke, without a hand-written override on every one of the fifty-odd node classes —
/// overrides that would silently go stale the first time someone adds a property.
/// </remarks>
internal static class SyntaxNodeChildren
{
    private static readonly ConcurrentDictionary<Type, Func<SyntaxNode, IEnumerable<SyntaxNode>>[]> Accessors = new();

    public static IEnumerable<SyntaxNode> Of(SyntaxNode node)
    {
        foreach (Func<SyntaxNode, IEnumerable<SyntaxNode>> accessor in
                 Accessors.GetOrAdd(node.GetType(), BuildAccessors))
        {
            foreach (SyntaxNode child in accessor(node))
                yield return child;
        }
    }

    private static Func<SyntaxNode, IEnumerable<SyntaxNode>>[] BuildAccessors(Type type)
    {
        List<Func<SyntaxNode, IEnumerable<SyntaxNode>>> accessors = [];

        // DeclaredOnly walked from the base down, so that inherited properties come first and
        // children end up in the order a reader of the class would expect.
        foreach (Type level in Hierarchy(type))
        {
            foreach (PropertyInfo property in level.GetProperties(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (property.GetIndexParameters().Length > 0 || property.GetMethod is null)
                    continue;

                if (typeof(SyntaxNode).IsAssignableFrom(property.PropertyType))
                {
                    accessors.Add(node => Single(property.GetValue(node) as SyntaxNode));
                    continue;
                }

                if (IsNodeSequence(property.PropertyType))
                    accessors.Add(node => Sequence(property.GetValue(node)));
            }
        }

        return accessors.ToArray();
    }

    private static IEnumerable<Type> Hierarchy(Type type)
    {
        List<Type> levels = [];
        for (Type? current = type; current is not null && current != typeof(object); current = current.BaseType)
            levels.Add(current);

        levels.Reverse();
        return levels;
    }

    private static bool IsNodeSequence(Type type)
    {
        if (type == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(type))
            return false;

        foreach (Type contract in type.GetInterfaces().Append(type))
        {
            if (contract.IsGenericType
                && contract.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                && typeof(SyntaxNode).IsAssignableFrom(contract.GetGenericArguments()[0]))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<SyntaxNode> Single(SyntaxNode? node)
    {
        if (node is not null)
            yield return node;
    }

    private static IEnumerable<SyntaxNode> Sequence(object? value)
    {
        if (value is not IEnumerable enumerable)
            yield break;

        foreach (object? item in enumerable)
        {
            if (item is SyntaxNode node)
                yield return node;
        }
    }
}
