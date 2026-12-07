using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Components;

internal static class VisibleSubjects
{
    /// <summary>
    /// Gets the items the viewer may see, see <see cref="IUserPermissions.IsVisible"/>, in their order. Returns
    /// <paramref name="items"/> itself, not a copy, when every item is visible.
    /// </summary>
    public static T[] GetVisible<T>(this IUserPermissions permissions, T[] items)
        where T : IInterceptorSubject
    {
        foreach (var item in items)
        {
            if (!permissions.IsVisible(item))
            {
                return items.Where(shown => permissions.IsVisible(shown)).ToArray();
            }
        }

        return items;
    }
}
