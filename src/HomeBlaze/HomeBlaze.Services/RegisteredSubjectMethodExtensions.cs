using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Services;

/// <summary>
/// Extension methods for discovering methods on subjects via MethodMetadata properties.
/// </summary>
public static class RegisteredSubjectMethodExtensions
{
    /// <summary>
    /// Gets the methods (operations and queries) of the subject, ordered by Position. With
    /// <paramref name="browsableOnly"/>, the methods that are not <see cref="MethodMetadata.IsBrowsable"/> are left out,
    /// and with <paramref name="excludeMethodsWithPurpose"/>, the methods that have a purpose other than
    /// <see cref="OperationPurpose.None"/>.
    /// </summary>
    public static IReadOnlyList<MethodMetadata> GetAllMethods(
        this RegisteredSubject subject, bool browsableOnly, bool excludeMethodsWithPurpose = false)
    {
        return subject.Properties
            .Where(CanContainMethodMetadata)
            .Select(property => property.GetValue())
            .OfType<MethodMetadata>()
            .Where(method => (!browsableOnly || method.IsBrowsable) &&
                (!excludeMethodsWithPurpose || method.Purpose == OperationPurpose.None))
            .OrderBy(method => method.Position)
            .ToList();
    }

    /// <summary>
    /// Gets the delete operation of the subject: the operation whose purpose is <see cref="OperationPurpose.Delete"/>, the
    /// one with the lowest position when there are several (an arbitrary one of those with equal positions), or null when
    /// it has none. With <paramref name="browsableOnly"/>, an operation that is not
    /// <see cref="MethodMetadata.IsBrowsable"/> is not considered.
    /// </summary>
    public static MethodMetadata? GetDeleteOperation(this RegisteredSubject subject, bool browsableOnly)
    {
        MethodMetadata? deleteOperation = null;
        foreach (var property in subject.Properties)
        {
            if (property.TryGetMethodMetadata() is { Kind: MethodKind.Operation, Purpose: OperationPurpose.Delete } method &&
                (!browsableOnly || method.IsBrowsable) &&
                (deleteOperation is null || method.Position < deleteOperation.Position))
            {
                deleteOperation = method;
            }
        }

        return deleteOperation;
    }

    /// <summary>
    /// Gets whether the operation or query that the method property holds is enabled: the value of its
    /// <see cref="KnownAttributes.IsEnabled"/> attribute, true without one.
    /// </summary>
    public static bool IsMethodEnabled(this RegisteredSubjectProperty methodProperty)
    {
        return methodProperty.TryGetAttribute(KnownAttributes.IsEnabled)?.GetValue() as bool? ?? true;
    }

    /// <summary>
    /// Gets the operation or query that the property holds, or null when it holds none. The value of a property whose
    /// type cannot hold a <see cref="MethodMetadata"/> is not read.
    /// </summary>
    public static MethodMetadata? TryGetMethodMetadata(this RegisteredSubjectProperty property)
    {
        return CanContainMethodMetadata(property) ? property.GetValue() as MethodMetadata : null;
    }

    private static bool CanContainMethodMetadata(RegisteredSubjectProperty property)
    {
        // A metadata subclass may implement an interface not implemented by MethodMetadata itself.
        return property.Type.IsInterface ||
            property.Type.IsAssignableFrom(typeof(MethodMetadata)) ||
            typeof(MethodMetadata).IsAssignableFrom(property.Type);
    }
}
