using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Display;
using HomeBlaze.Services.Messaging;
using Namotion.Interceptor;
using Namotion.Interceptor.Expressions;

namespace HomeBlaze.Automation.Expressions;

/// <summary>
/// Reads the members of an event payload: the public properties of its record, found once per type, without those that
/// <see cref="SecretValueTypes.IsSecret"/> tells. A member that holds a subject continues the path into that subject, as
/// in <c>event/Button/Name</c>. A value that <see cref="SecretValueTypes.HoldsSecret"/>, such as a payload with a hidden
/// member, is missing.
/// </summary>
internal static class EventPayloadReader
{
    /// <summary>Reads the payload itself, which is missing when it holds a secret.</summary>
    public static ExpressionValue Read(IEvent payload) => FromValue(payload);

    /// <summary>
    /// Reads the member path from the payload, a path into a subject with <paramref name="permissions"/>; an unknown member
    /// or a path into a value that is no subject is missing.
    /// </summary>
    public static ExpressionValue Read(IEvent payload, string memberPath, SubjectPathResolver resolver, IUserPermissions permissions)
    {
        var separator = memberPath.IndexOf(SubjectPathResolver.Separator);
        var name = separator < 0 ? memberPath : memberPath[..separator];
        if (!SubjectEvents.GetPayloadMembers(payload.GetType()).TryGetValue(name, out var member))
        {
            return ExpressionValue.Missing;
        }

        var value = member.GetValue(payload);
        if (separator < 0)
        {
            return FromValue(value);
        }

        return value is IInterceptorSubject subject
            ? resolver.ReadFrom(memberPath[(separator + 1)..], subject, permissions)
            : ExpressionValue.Missing;
    }

    private static ExpressionValue FromValue(object? value) =>
        value is not null && SecretValueTypes.HoldsSecret(value) ? ExpressionValue.Missing : ExpressionValue.FromValue(value);
}
