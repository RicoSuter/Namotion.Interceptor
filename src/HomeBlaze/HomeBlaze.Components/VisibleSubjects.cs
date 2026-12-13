using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Components;

internal static class VisibleSubjects
{
    /// <summary>
    /// Gets the items the viewer may see, see <see cref="IUserPermissions.CanRead(Namotion.Interceptor.Registry.Abstractions.RegisteredSubject)"/>, in their order. Returns
    /// <paramref name="items"/> itself, not a copy, when every item is visible.
    /// </summary>
    public static T[] GetVisible<T>(this IUserPermissions permissions, T[] items)
        where T : IInterceptorSubject
    {
        foreach (var item in items)
        {
            if (!permissions.CanRead(item))
            {
                return items.Where(shown => permissions.CanRead(shown)).ToArray();
            }
        }

        return items;
    }
}
