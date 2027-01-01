using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// A viewer that may do everything except what the sets name. As in production, every action needs read: a member it may
/// not read, which includes every member of a subject in <see cref="NotReadable"/>, is neither written, run nor its history
/// read, and the metadata of a subject in <see cref="NotReadable"/> is not written. A member is administered only while
/// <see cref="IsFullAdministrator"/> is set. A configuration member is written, and a method that requires administration
/// runs, only when the viewer may administer its member. Linked into the test projects that need a viewer with fixed
/// permissions. The sets may change during a test; <see cref="RaiseChanged"/> then tells the components.
/// </summary>
public sealed class TestUserPermissions : IUserPermissions
{
    /// <summary>The members the viewer may not read.</summary>
    public HashSet<RegisteredSubjectProperty> CannotRead { get; init; } = [];

    /// <summary>The members the viewer may not write.</summary>
    public HashSet<RegisteredSubjectProperty> CannotWrite { get; init; } = [];

    /// <summary>The subjects whose metadata the viewer may not write, or that of the property, whether or not it exists.</summary>
    public HashSet<(IInterceptorSubject Subject, string? PropertyName)> CannotWriteMetadata { get; init; } = [];

    /// <summary>The members whose methods the viewer may not run.</summary>
    public HashSet<RegisteredSubjectProperty> CannotInvoke { get; init; } = [];

    /// <summary>The members the viewer may not administer.</summary>
    public HashSet<RegisteredSubjectProperty> CannotAdminister { get; init; } = [];

    /// <summary>The members whose recorded history the viewer may not read.</summary>
    public HashSet<RegisteredSubjectProperty> CannotReadHistory { get; init; } = [];

    /// <summary>The subjects the viewer may not read.</summary>
    public HashSet<IInterceptorSubject> NotReadable { get; init; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether the viewer is a full administrator; true by default.</summary>
    public bool IsFullAdministrator { get; set; } = true;

    /// <summary>The members whose value the viewer is shown otherwise than it is, each with the value shown.</summary>
    public Dictionary<RegisteredSubjectProperty, object?> ShownValues { get; init; } = [];

    public event Action? Changed;

    /// <summary>Called with the member right after <see cref="CanRead(RegisteredSubjectProperty)"/> refused it, so that a test can change the sets and the graph before the next check.</summary>
    public Action<RegisteredSubjectProperty>? ReadRefused { get; set; }

    public bool CanRead(RegisteredSubjectProperty member)
    {
        var canRead = !CannotRead.Contains(member) && CanRead(member.Parent);
        if (!canRead)
        {
            ReadRefused?.Invoke(member);
        }

        return canRead;
    }

    public bool CanRead(RegisteredSubject subject) => !NotReadable.Contains(subject.Subject);

    public object? GetValue(RegisteredSubjectProperty member) => ShownValues.TryGetValue(member, out var value) ? value : member.GetValue();

    public bool CanWrite(RegisteredSubjectProperty member) =>
        CanRead(member) && (member.IsConfigurationProperty() ? CanAdminister(member) : !CannotWrite.Contains(member));

    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) =>
        !CannotWriteMetadata.Contains((subject.Subject, propertyName)) && CanRead(subject) &&
        MetadataTargets.CanHaveMetadata(subject, propertyName);

    /// <summary>Called with the member right before <see cref="CanInvoke"/> answers, so that a test can change the sets between two checks.</summary>
    public Action<RegisteredSubjectProperty>? InvokeChecking { get; set; }

    public bool CanInvoke(RegisteredSubjectProperty member)
    {
        InvokeChecking?.Invoke(member);
        return !CannotInvoke.Contains(member) &&
            CanRead(member) && (member.TryGetMethodMetadata()?.RequiresAdministration != true || CanAdminister(member));
    }

    /// <summary>Called with the member right before <see cref="CanAdminister"/> answers, so that a test can change the sets between two checks.</summary>
    public Action<RegisteredSubjectProperty>? AdministerChecking { get; set; }

    public bool CanAdminister(RegisteredSubjectProperty member)
    {
        AdministerChecking?.Invoke(member);
        return IsFullAdministrator && !CannotAdminister.Contains(member);
    }

    public bool CanReadHistory(RegisteredSubjectProperty member) => CanRead(member) && !CannotReadHistory.Contains(member);

    /// <summary>The number of handlers subscribed to <see cref="Changed"/>.</summary>
    public int ChangedSubscriberCount => Changed?.GetInvocationList().Length ?? 0;

    /// <summary>Raises <see cref="Changed"/>, as the application does after a role change.</summary>
    public void RaiseChanged() => Changed?.Invoke();
}
