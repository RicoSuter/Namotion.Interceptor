using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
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
    public static MethodMetadata? GetDeleteOperation(this RegisteredSubject subject, bool browsableOnly) =>
        GetOperation(subject, OperationPurpose.Delete, browsableOnly);

    /// <summary>
    /// Gets the edit operation of the subject: the operation whose purpose is <see cref="OperationPurpose.Edit"/>, the one
    /// with the lowest position when there are several (an arbitrary one of those with equal positions), or null when it
    /// has none. With <paramref name="browsableOnly"/>, an operation that is not <see cref="MethodMetadata.IsBrowsable"/>
    /// is not considered.
    /// </summary>
    public static MethodMetadata? GetEditOperation(this RegisteredSubject subject, bool browsableOnly) =>
        GetOperation(subject, OperationPurpose.Edit, browsableOnly);

    /// <summary>
    /// Gets whether the viewer may save the edit component of the subject through its edit operation, see
    /// <see cref="GetEditOperation"/>: the subject has a browsable one, it is enabled, see
    /// <see cref="IsMethodEnabled"/>, and <see cref="IUserPermissions.CanInvoke"/> allows its member. False for a subject
    /// without one and for a subject that is not registered.
    /// </summary>
    public static bool CanInvokeEditOperation(this IUserPermissions permissions, IInterceptorSubject subject) =>
        subject.TryGetRegisteredSubject() is { } registered &&
        registered.GetEditOperation(browsableOnly: true) is { } editOperation &&
        registered.TryGetProperty(editOperation.PropertyName) is { } member &&
        member.IsMethodEnabled() &&
        permissions.CanInvoke(member);

    /// <summary>
    /// Gets whether the viewer may save the edit component of the subject through its edit operation instead of
    /// administering its configuration: the subject has no configuration members, whose change needs
    /// <see cref="UserPermissionsExtensions.CanAdministerConfiguration"/> whatever saves it, and
    /// <see cref="CanInvokeEditOperation"/> allows its edit operation.
    /// </summary>
    public static bool CanSaveThroughEditOperation(this IUserPermissions permissions, IInterceptorSubject subject) =>
        !subject.HasConfigurationProperties() && permissions.CanInvokeEditOperation(subject);

    /// <summary>
    /// Gets whether the viewer may use the editor of a subject that is no storage file: save its edit component through its
    /// edit operation, see <see cref="CanSaveThroughEditOperation"/>, or administer its configuration, see
    /// <see cref="UserPermissionsExtensions.CanAdministerConfiguration"/>, which requires at least one configuration member.
    /// </summary>
    /// <param name="permissions">The permissions of the viewer.</param>
    /// <param name="subject">The subject to edit.</param>
    /// <param name="hasEditComponent">Whether the subject has an edit component, which alone saves through its edit operation.</param>
    public static bool CanOpenSubjectEditor(this IUserPermissions permissions, IInterceptorSubject subject, bool hasEditComponent) =>
        (hasEditComponent && permissions.CanSaveThroughEditOperation(subject)) || permissions.CanAdministerConfiguration(subject);

    private static MethodMetadata? GetOperation(RegisteredSubject subject, OperationPurpose purpose, bool browsableOnly)
    {
        MethodMetadata? operation = null;
        foreach (var property in subject.Properties)
        {
            if (property.TryGetMethodMetadata() is { Kind: MethodKind.Operation } method &&
                method.Purpose == purpose &&
                (!browsableOnly || method.IsBrowsable) &&
                (operation is null || method.Position < operation.Position))
            {
                operation = method;
            }
        }

        return operation;
    }

    /// <summary>
    /// Gets whether the operation or query that the method property holds is enabled: its
    /// <see cref="KnownAttributes.IsEnabled"/> attribute is not false, and it has no <see cref="GetMethodDisabledReason"/>.
    /// </summary>
    public static bool IsMethodEnabled(this RegisteredSubjectProperty methodProperty)
    {
        return methodProperty.TryGetAttribute(KnownAttributes.IsEnabled)?.GetValue() is not false && methodProperty.GetMethodDisabledReason() is null;
    }

    /// <summary>
    /// Gets why the operation or query that the method property holds is not enabled: the value of its
    /// <see cref="KnownAttributes.DisabledReason"/> attribute, or null when that is missing, null or empty.
    /// </summary>
    public static string? GetMethodDisabledReason(this RegisteredSubjectProperty methodProperty)
    {
        return methodProperty.TryGetAttribute(KnownAttributes.DisabledReason)?.GetValue() is string { Length: > 0 } reason ? reason : null;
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
