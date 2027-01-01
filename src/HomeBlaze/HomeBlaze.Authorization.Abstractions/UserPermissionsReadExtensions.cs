using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Namotion.Interceptor;

namespace HomeBlaze.Authorization.Abstractions;

/// <summary>
/// Reads a property of a subject for a user: the getter runs only when the user may read the property, see
/// <see cref="UserPermissionsExtensions.CanRead(IUserPermissions, IInterceptorSubject, string)"/>, and a subject that
/// is the value is also checked with <see cref="UserPermissionsExtensions.CanRead(IUserPermissions, IInterceptorSubject)"/>.
/// </summary>
/// <remarks>
/// The getter is a lambda that reads one property of its parameter, such as <c>static device => device.Title</c>. The
/// property that is checked is named by the source text of the getter, which the compiler passes, and a text of any other
/// form throws an <see cref="ArgumentException"/>. Whether the lambda reads the property that its text names is not checked
/// when it runs, so the text is never passed by hand.
/// </remarks>
public static class UserPermissionsReadExtensions
{
    private static readonly ConcurrentDictionary<string, string> PropertyNames = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the value of a property of the subject when the user may read it, otherwise <paramref name="fallback"/>, also
    /// without a subject.
    /// </summary>
    /// <remarks>
    /// The value is the one the getter returns, not the one <see cref="IUserPermissions.GetValue"/> shows. A collection of
    /// subjects, also one typed as an interface that subjects implement, is read with <c>ReadSubjects</c>. A collection of a type
    /// that implements <see cref="IInterceptorSubject"/> throws an <see cref="ArgumentException"/>; the items of any other
    /// collection are not checked.
    /// </remarks>
    /// <param name="permissions">The permissions of the user.</param>
    /// <param name="subject">The subject, or null.</param>
    /// <param name="getter">A lambda that reads one property of the subject, such as <c>static device => device.Title</c>.</param>
    /// <param name="fallback">The value when the user may not read the property or the subject that is its value.</param>
    /// <param name="getterText">The source text of <paramref name="getter"/>, which the compiler passes.</param>
    public static T Read<TSubject, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] T>(
        this IUserPermissions permissions,
        TSubject? subject,
        Func<TSubject, T> getter,
        T fallback,
        [CallerArgumentExpression(nameof(getter))] string getterText = "")
        where TSubject : class =>
        permissions.TryRead(subject, getter, out var value, getterText) ? value : fallback;

    /// <summary>
    /// Gets the value of a property of the subject when the user may read it; false when not, also without a subject, so
    /// that an unreadable value differs from a null one.
    /// </summary>
    /// <remarks>
    /// The value is the one the getter returns, not the one <see cref="IUserPermissions.GetValue"/> shows. A collection of
    /// subjects, also one typed as an interface that subjects implement, is read with <c>TryReadSubjects</c>. A collection of a type
    /// that implements <see cref="IInterceptorSubject"/> throws an <see cref="ArgumentException"/>; the items of any other
    /// collection are not checked.
    /// </remarks>
    /// <param name="permissions">The permissions of the user.</param>
    /// <param name="subject">The subject, or null.</param>
    /// <param name="getter">A lambda that reads one property of the subject, such as <c>static device => device.Title</c>.</param>
    /// <param name="value">The value, or the default when false.</param>
    /// <param name="getterText">The source text of <paramref name="getter"/>, which the compiler passes.</param>
    public static bool TryRead<TSubject, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] T>(
        this IUserPermissions permissions,
        TSubject? subject,
        Func<TSubject, T> getter,
        [MaybeNullWhen(false)] out T value,
        [CallerArgumentExpression(nameof(getter))] string getterText = "")
        where TSubject : class
    {
        if (ValueKind<T>.IsSubjectCollection)
        {
            throw new ArgumentException(
                $"The property '{getterText}' holds subjects, which are read with ReadSubjects or TryReadSubjects so that each one is checked.",
                nameof(getter));
        }

        if (CanRead(permissions, subject, getterText))
        {
            var candidate = getter(subject);
            if (candidate is not IInterceptorSubject child || permissions.CanRead(child))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Gets the subjects of a property of the subject that the user may read, when the user may read the property; empty
    /// when not, also without a subject. An item that is not an <see cref="IInterceptorSubject"/> is left out.
    /// </summary>
    /// <remarks>
    /// The subjects are filtered when the result is enumerated, so it is enumerated within the render and not kept.
    /// </remarks>
    /// <param name="permissions">The permissions of the user.</param>
    /// <param name="subject">The subject, or null.</param>
    /// <param name="getter">A lambda that reads one property of the subject, such as <c>static device => device.Switches</c>.</param>
    /// <param name="getterText">The source text of <paramref name="getter"/>, which the compiler passes.</param>
    public static IEnumerable<TChild> ReadSubjects<TSubject, TChild>(
        this IUserPermissions permissions,
        TSubject? subject,
        Func<TSubject, IEnumerable<TChild>?> getter,
        [CallerArgumentExpression(nameof(getter))] string getterText = "")
        where TSubject : class
        where TChild : class =>
        permissions.TryReadSubjects(subject, getter, out var children, getterText) ? children : [];

    /// <summary>
    /// Gets the values of a dictionary property of the subject that the user may read, when the user may read the property;
    /// empty when not, also without a subject. A value that is not an <see cref="IInterceptorSubject"/> is left out.
    /// </summary>
    /// <remarks>
    /// The subjects are filtered when the result is enumerated, so it is enumerated within the render and not kept.
    /// </remarks>
    /// <param name="permissions">The permissions of the user.</param>
    /// <param name="subject">The subject, or null.</param>
    /// <param name="getter">A lambda that reads one property of the subject, such as <c>static device => device.Switches</c>.</param>
    /// <param name="getterText">The source text of <paramref name="getter"/>, which the compiler passes.</param>
    public static IEnumerable<TChild> ReadSubjects<TSubject, TKey, TChild>(
        this IUserPermissions permissions,
        TSubject? subject,
        Func<TSubject, IEnumerable<KeyValuePair<TKey, TChild>>?> getter,
        [CallerArgumentExpression(nameof(getter))] string getterText = "")
        where TSubject : class
        where TChild : class =>
        permissions.TryReadSubjects(subject, getter, out var children, getterText) ? children : [];

    /// <summary>
    /// Gets the subjects of a property of the subject that the user may read; false when the user may not read the
    /// property, also without a subject, so that an unreadable property differs from an empty one. An item that is not an
    /// <see cref="IInterceptorSubject"/> is left out.
    /// </summary>
    /// <remarks>
    /// The subjects are filtered when the result is enumerated, so it is enumerated within the render and not kept.
    /// </remarks>
    /// <param name="permissions">The permissions of the user.</param>
    /// <param name="subject">The subject, or null.</param>
    /// <param name="getter">A lambda that reads one property of the subject, such as <c>static device => device.Switches</c>.</param>
    /// <param name="subjects">The subjects the user may read, empty when false or when the property holds none.</param>
    /// <param name="getterText">The source text of <paramref name="getter"/>, which the compiler passes.</param>
    public static bool TryReadSubjects<TSubject, TChild>(
        this IUserPermissions permissions,
        TSubject? subject,
        Func<TSubject, IEnumerable<TChild>?> getter,
        out IEnumerable<TChild> subjects,
        [CallerArgumentExpression(nameof(getter))] string getterText = "")
        where TSubject : class
        where TChild : class
    {
        if (!CanRead(permissions, subject, getterText))
        {
            subjects = [];
            return false;
        }

        subjects = getter(subject) is { } children ? FilterReadable(permissions, children) : [];
        return true;
    }

    /// <summary>
    /// Gets the values of a dictionary property of the subject that the user may read; false when the user may not read the
    /// property, also without a subject, so that an unreadable property differs from an empty one. A value that is not an
    /// <see cref="IInterceptorSubject"/> is left out.
    /// </summary>
    /// <remarks>
    /// The subjects are filtered when the result is enumerated, so it is enumerated within the render and not kept.
    /// </remarks>
    /// <param name="permissions">The permissions of the user.</param>
    /// <param name="subject">The subject, or null.</param>
    /// <param name="getter">A lambda that reads one property of the subject, such as <c>static device => device.Switches</c>.</param>
    /// <param name="subjects">The subjects the user may read, empty when false or when the property holds none.</param>
    /// <param name="getterText">The source text of <paramref name="getter"/>, which the compiler passes.</param>
    public static bool TryReadSubjects<TSubject, TKey, TChild>(
        this IUserPermissions permissions,
        TSubject? subject,
        Func<TSubject, IEnumerable<KeyValuePair<TKey, TChild>>?> getter,
        out IEnumerable<TChild> subjects,
        [CallerArgumentExpression(nameof(getter))] string getterText = "")
        where TSubject : class
        where TChild : class
    {
        if (!CanRead(permissions, subject, getterText))
        {
            subjects = [];
            return false;
        }

        subjects = getter(subject) is { } children ? FilterReadableValues(permissions, children) : [];
        return true;
    }

    private static bool CanRead<TSubject>(IUserPermissions permissions, [NotNullWhen(true)] TSubject? subject, string getterText)
        where TSubject : class
    {
        var propertyName = GetPropertyName(getterText);
        return subject switch
        {
            null => false,
            IInterceptorSubject interceptorSubject => permissions.CanRead(interceptorSubject, propertyName),
            _ => throw new ArgumentException($"The value of type '{subject.GetType()}' that '{getterText}' reads is not a subject.", nameof(subject))
        };
    }

    private static IEnumerable<TChild> FilterReadable<TChild>(IUserPermissions permissions, IEnumerable<TChild> children)
        where TChild : class
    {
        foreach (var child in children)
        {
            if (child is IInterceptorSubject childSubject && permissions.CanRead(childSubject))
            {
                yield return child;
            }
        }
    }

    private static IEnumerable<TChild> FilterReadableValues<TKey, TChild>(IUserPermissions permissions, IEnumerable<KeyValuePair<TKey, TChild>> children)
        where TChild : class
    {
        foreach (var child in children)
        {
            if (child.Value is IInterceptorSubject childSubject && permissions.CanRead(childSubject))
            {
                yield return child.Value;
            }
        }
    }

    // The source text of each call is a constant, so the cache holds one entry per distinct getter text.
    private static string GetPropertyName(string getterText) =>
        PropertyNames.GetOrAdd(getterText, static text => GetterText.TryParsePropertyName(text, out var name)
            ? name
            : throw new ArgumentException(
                $"The getter '{text}' must read one property of its parameter, such as 'static device => device.Title', so that the property can be checked."));

    /// <summary>Whether <typeparamref name="T"/> is a collection of subjects, which <c>Read</c> would return unchecked.</summary>
    private static class ValueKind<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] T>
    {
        public static readonly bool IsSubjectCollection = IsCollectionOfSubjects(typeof(T));

        private static bool IsCollectionOfSubjects([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] Type type)
        {
            if (type == typeof(string))
            {
                return false;
            }

            if (type.IsArray)
            {
                return IsSubjectType(type.GetElementType()!);
            }

            foreach (var enumerable in type.IsInterface ? type.GetInterfaces().Append(type) : type.GetInterfaces())
            {
                if (enumerable.IsGenericType && enumerable.GetGenericTypeDefinition() == typeof(IEnumerable<>) &&
                    IsSubjectItem(enumerable.GetGenericArguments()[0]))
                {
                    return true;
                }
            }

            return false;
        }

        // A subject, or the entry of a dictionary whose values are subjects.
        private static bool IsSubjectItem(Type item) =>
            IsSubjectType(item) ||
            (item.IsGenericType && item.GetGenericTypeDefinition() == typeof(KeyValuePair<,>) && IsSubjectType(item.GetGenericArguments()[1]));

        private static bool IsSubjectType(Type type) => typeof(IInterceptorSubject).IsAssignableFrom(type);
    }
}
