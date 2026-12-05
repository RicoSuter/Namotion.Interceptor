using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// Reads and shows what the predicates allow, everything by default, shows the values getValue returns, and writes the
/// metadata canWriteMetadata allows, none by default. Allows nothing else.
/// </summary>
internal sealed class ReadablePermissions(
    Func<RegisteredSubjectProperty, bool>? canRead = null,
    Func<RegisteredSubject, bool>? canShow = null,
    Func<RegisteredSubjectProperty, object?>? getValue = null,
    Func<RegisteredSubject, string?, bool>? canWriteMetadata = null) : IUserPermissions
{
    public event Action? Changed
    {
        add { }
        remove { }
    }

    public bool CanRead(RegisteredSubjectProperty member) => canRead?.Invoke(member) ?? true;

    public object? GetValue(RegisteredSubjectProperty member) => getValue is null ? member.GetValue() : getValue(member);

    public bool CanWrite(RegisteredSubjectProperty member) => false;

    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => canWriteMetadata?.Invoke(subject, propertyName) ?? false;

    public bool CanInvoke(RegisteredSubjectProperty member) => false;

    public bool CanAdminister(RegisteredSubjectProperty member) => false;

    public bool CanReadHistory(RegisteredSubjectProperty member) => false;

    public bool CanShow(RegisteredSubject subject) => canShow?.Invoke(subject) ?? true;

    public bool HoldsAllRoles(IReadOnlyCollection<string> roles) => false;

    public bool CanActThrough(IReadOnlyCollection<string> roles) => false;

    public IReadOnlyList<string> GetRolesWithDenyRulesMissingFrom(IReadOnlyCollection<string> roles) => [];
}
