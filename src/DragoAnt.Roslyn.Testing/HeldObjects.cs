using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;

namespace DragoAnt.Roslyn.Testing;

/// <summary>Looks through the fields of objects for something that belongs to one compilation.</summary>
internal static class HeldObjects
{
    private static readonly Type[] Forbidden = [typeof(Compilation), typeof(ISymbol), typeof(SyntaxNode), typeof(SyntaxTree), typeof(SemanticModel), typeof(IOperation)];

    /// <summary>The way to the nearest such object, or null.</summary>
    // WHY: only fields and arrays, never an enumerator or a property: those run code of the user, and a default ImmutableArray throws.
    public static (string Path, Type Type)? Find(IEnumerable<object?> roots)
    {
        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
        Queue<(object Value, string Path)> next = new();
        foreach (var root in roots)
        {
            Add(root, root?.GetType().Name ?? string.Empty);
        }

        while (next.TryDequeue(out var item))
        {
            var (value, path) = item;
            var type = value.GetType();
            if (Array.Exists(Forbidden, forbidden => forbidden.IsAssignableFrom(type)))
            {
                return (path, type);
            }

            if (value is Array array)
            {
                var index = 0;
                foreach (var element in array)
                {
                    Add(element, FormattableString.Invariant($"{path}[{index++}]"));
                }

                continue;
            }

            for (var level = type; level is not null; level = level.BaseType)
            {
                foreach (var field in level.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!field.FieldType.IsPointer && !IsPlain(field.FieldType))
                    {
                        Add(field.GetValue(value), path + Name(field));
                    }
                }
            }
        }

        return null;

        void Add(object? value, string path)
        {
            // WHY: a type or a method leads to everything the process has loaded.
            if (value is not null and not MemberInfo and not Assembly and not Module && !IsPlain(value.GetType()) && (value is ValueType || seen.Add(value)))
            {
                next.Enqueue((value, path));
            }
        }
    }

    private static bool IsPlain(Type type) =>
        type.IsPrimitive || type.IsEnum || type == typeof(string) || (type.IsArray && IsPlain(type.GetElementType()!));

    private static string Name(FieldInfo field)
    {
        if (field.DeclaringType is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            return string.Empty;
        }

        return "." + (field.Name.StartsWith('<') && field.Name.IndexOf('>', StringComparison.Ordinal) is > 1 and var end ? field.Name[1..end] : field.Name);
    }
}
