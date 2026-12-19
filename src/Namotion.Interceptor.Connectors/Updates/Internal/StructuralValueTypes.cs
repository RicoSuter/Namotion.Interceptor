using System.Collections;
using System.Collections.Concurrent;

namespace Namotion.Interceptor.Connectors.Updates.Internal;

/// <summary>
/// Classifies the runtime type of an enumerable value held by a property declared as <see cref="object"/>:
/// structural when an item of it could be a subject, which the lifecycle would attach as a child.
/// </summary>
internal static class StructuralValueTypes
{
    private static readonly ConcurrentDictionary<Type, bool> IsStructuralCache = new();

    /// <summary>
    /// Returns true unless every item type <paramref name="enumerableType"/> declares provably cannot be a subject:
    /// a value type, <see cref="string"/> or another sealed class that does not implement <see cref="IInterceptorSubject"/>.
    /// A non-generic enumerable is structural.
    /// </summary>
    public static bool IsStructural(Type enumerableType)
    {
        return IsStructuralCache.TryGetValue(enumerableType, out var result)
            ? result
            : IsStructuralCache.GetOrAdd(enumerableType, static type => Classify(type));
    }

    private static bool Classify(Type type)
    {
        // A multi-dimensional array implements only the non-generic IList, but its element type is known.
        if (type.IsArray)
        {
            return CanBeSubject(type.GetElementType()!);
        }

        var hasGenericEnumerable = false;
        var hasGenericDictionary = false;

        foreach (var interfaceType in type.GetInterfaces())
        {
            if (!interfaceType.IsGenericType)
            {
                continue;
            }

            var definition = interfaceType.GetGenericTypeDefinition();
            if (definition == typeof(IEnumerable<>))
            {
                hasGenericEnumerable = true;
                if (CanBeSubject(interfaceType.GenericTypeArguments[0]))
                {
                    return true;
                }
            }
            else if (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>))
            {
                hasGenericDictionary = true;
                if (CanBeSubject(interfaceType.GenericTypeArguments[1]))
                {
                    return true;
                }
            }
        }

        // The lifecycle reads a non-generic dictionary through its untyped values.
        return !hasGenericEnumerable ||
               (typeof(IDictionary).IsAssignableFrom(type) && !hasGenericDictionary);
    }

    private static bool CanBeSubject(Type itemType) =>
        typeof(IInterceptorSubject).IsAssignableFrom(itemType) ||
        !(itemType.IsValueType || itemType.IsSealed);
}
