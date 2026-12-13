using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization.Abstractions;

/// <summary>Permissions with the same answer to every question: <see cref="Unrestricted"/> allows everything and <see cref="DenyAll"/> denies everything and holds no role.</summary>
public sealed class FixedPermissions : IUserPermissions
{
    private readonly bool _isAllowed;

    private FixedPermissions(bool isAllowed) => _isAllowed = isAllowed;

    /// <summary>Gets the permissions for tests and tools that show the graph without a person: everything is allowed.</summary>
    public static FixedPermissions Unrestricted { get; } = new(true);

    /// <summary>Gets the permissions used when no authentication is configured or while a password must change: the user may do and see nothing and holds no role.</summary>
    public static FixedPermissions DenyAll { get; } = new(false);

    /// <inheritdoc />
    public bool IsFullAdministrator => _isAllowed;

    /// <inheritdoc />
    public bool CanRead(RegisteredSubjectProperty member) => _isAllowed;

    /// <inheritdoc />
    public bool CanWrite(RegisteredSubjectProperty member) => _isAllowed;

    /// <inheritdoc />
    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) =>
        _isAllowed && MetadataTargets.CanHaveMetadata(subject, propertyName);

    /// <inheritdoc />
    public bool CanInvoke(RegisteredSubjectProperty member) => _isAllowed;

    /// <inheritdoc />
    public bool CanEdit(RegisteredSubjectProperty member) => _isAllowed;

    /// <inheritdoc />
    public bool CanAdminister(RegisteredSubjectProperty member) => _isAllowed;

    /// <inheritdoc />
    public bool CanReadHistory(RegisteredSubjectProperty member) => _isAllowed;

    /// <inheritdoc />
    public bool IsVisible(RegisteredSubject subject) => _isAllowed;

    /// <inheritdoc />
    public ActThroughResult GetActThrough(IReadOnlyCollection<string> roles) =>
        _isAllowed ? ActThroughResult.Allowed : ActThroughResult.Refuse(roles);
}
