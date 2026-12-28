using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Namotion.Interceptor;

namespace HomeBlaze.Services;

/// <summary>
/// Checks of <see cref="BrowsableAttribute"/> on subject types.
/// </summary>
public static class BrowsableExtensions
{
    // Weak, so that the types of an unloaded plugin are not kept alive.
    private static readonly ConditionalWeakTable<Type, BrowsableAttribute> AttributeByType = new();

    /// <summary>
    /// Gets whether the type of the subject is browsable, see <see cref="IsBrowsable(Type)"/>.
    /// </summary>
    public static bool IsBrowsable(this IInterceptorSubject subject) => IsBrowsable(subject.GetType());

    /// <summary>
    /// Gets whether the type is browsable: false when it, or a type it derives from, is marked <c>[Browsable(false)]</c>.
    /// The subjects of a type that is not browsable are internal parts of another subject and are not offered anywhere,
    /// but are still reached by their path.
    /// </summary>
    public static bool IsBrowsable(Type type) =>
        AttributeByType.GetValue(type, static candidate =>
            candidate.GetCustomAttribute<BrowsableAttribute>(inherit: true) ?? BrowsableAttribute.Yes).Browsable;
}
