using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Interceptors;

namespace Namotion.Interceptor.Registry.Tests.Models;

/// <summary>
/// A subject whose <c>...WithoutContext</c> methods make a write that found no context, as the generated setter
/// makes it, and run a callback right before the value lands.
/// </summary>
[InterceptorSubject]
public partial class RaceNode
{
    public partial RaceNode? Child { get; set; }

    public partial RaceNode[]? Children { get; set; }

    public partial Dictionary<string, RaceNode>? ChildrenByName { get; set; }

    [Derived]
    public bool HasChild => Child is not null;

    public void SetChildWithoutContext(RaceNode? value, Action beforeStore, Action? afterStore = null) =>
        SetWithoutContext(nameof(Child), value, beforeStore, static (node, newValue) => node._Child = newValue, afterStore);

    public void SetChildrenWithoutContext(RaceNode[]? value, Action beforeStore) =>
        SetWithoutContext(nameof(Children), value, beforeStore, static (node, newValue) => node._Children = newValue);

    public void SetChildrenByNameWithoutContext(Dictionary<string, RaceNode>? value, Action beforeStore) =>
        SetWithoutContext(nameof(ChildrenByName), value, beforeStore, static (node, newValue) => node._ChildrenByName = newValue);

    private void SetWithoutContext<TProperty>(string name, TProperty value, Action beforeStore, Action<RaceNode, TProperty> store,
        Action? afterStore = null)
    {
        InterceptorExecutor.SetPropertyValueWithoutContext(this, name, value, (subject, newValue) =>
        {
            beforeStore();
            store((RaceNode)subject, newValue);
            afterStore?.Invoke();
        });
    }
}
