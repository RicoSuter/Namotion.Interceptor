using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Components;

internal static class ReadableSubjects
{
    /// <summary>
    /// Gets the items the viewer may read, see <see cref="IUserPermissions.CanRead(Namotion.Interceptor.Registry.Abstractions.RegisteredSubject)"/>, in their order. Returns
    /// <paramref name="items"/> itself, not a copy, when every item is readable.
    /// </summary>
    public static T[] GetReadable<T>(this IUserPermissions permissions, T[] items)
        where T : IInterceptorSubject
    {
        foreach (var item in items)
        {
            if (!permissions.CanRead(item))
            {
                return items.Where(subject => permissions.CanRead(subject)).ToArray();
            }
        }

        return items;
    }
}
