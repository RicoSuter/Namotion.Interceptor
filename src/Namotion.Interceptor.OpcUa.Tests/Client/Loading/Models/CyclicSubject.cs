using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class CyclicSubject
{
    private Action? _afterNextWriteToItems;

    [OpcUaNode("Name")]
    public partial string? Name { get; set; }

    [OpcUaNode("First")]
    public partial CyclicSubject? First { get; set; }

    [OpcUaNode("Second")]
    public partial CyclicSubject? Second { get; set; }

    [OpcUaNode("Items")]
    public partial CyclicSubject[]? Items { get; set; }

    /// <summary>
    /// Runs an action after the next write to <see cref="Items"/>, also when the subject has no interceptors.
    /// </summary>
    public void RunAfterNextWriteToItems(Action action) => _afterNextWriteToItems = action;

    partial void OnItemsChanged(CyclicSubject[]? newValue)
    {
        var action = _afterNextWriteToItems;
        _afterNextWriteToItems = null;
        action?.Invoke();
    }
}
