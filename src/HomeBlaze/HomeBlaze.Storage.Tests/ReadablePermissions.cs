using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// Reads and shows what the predicates allow, everything by default, shows the values getValue returns, and writes the
/// metadata canWriteMetadata allows where there can be such metadata, none by default, and edits the pages canEdit allows,
/// none by default. Allows nothing else, and nothing on a member of a subject it does not show.
/// </summary>
internal sealed class ReadablePermissions(
    Func<RegisteredSubjectProperty, bool>? canRead = null,
    Func<RegisteredSubject, bool>? isVisible = null,
    Func<RegisteredSubjectProperty, object?>? getValue = null,
    Func<RegisteredSubject, string?, bool>? canWriteMetadata = null,
    Func<RegisteredSubjectProperty, bool>? canEdit = null) : IUserPermissions
{
    public bool CanRead(RegisteredSubjectProperty member) => (canRead?.Invoke(member) ?? true) && IsVisible(member.Parent);

    public object? GetValue(RegisteredSubjectProperty member) => getValue is null ? member.GetValue() : getValue(member);

    public bool CanWrite(RegisteredSubjectProperty member) => false;

    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) =>
        (canWriteMetadata?.Invoke(subject, propertyName) ?? false) && IsVisible(subject) &&
        MetadataTargets.CanHaveMetadata(subject, propertyName);

    public bool CanInvoke(RegisteredSubjectProperty member) => false;

    public bool CanEdit(RegisteredSubjectProperty member) => (canEdit?.Invoke(member) ?? false) && IsVisible(member.Parent);

    public bool CanAdminister(RegisteredSubjectProperty member) => false;

    public bool CanReadHistory(RegisteredSubjectProperty member) => false;

    public bool IsVisible(RegisteredSubject subject) => isVisible?.Invoke(subject) ?? true;

    public ActThroughResult GetActThrough(IReadOnlyCollection<string> roles) => ActThroughResult.Refuse(roles);
}
