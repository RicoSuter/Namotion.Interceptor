using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

/// <summary>
/// A subject whose <see cref="object.Equals(object?)"/> and <see cref="object.GetHashCode"/> compare by value,
/// which is legal for a hand-written subject and must not merge distinct graph nodes.
/// </summary>
[InterceptorSubject]
public partial class ValueEqualityItem
{
    [OpcUaNode("Value")]
    public partial double Value { get; set; }

    public string Key { get; init; } = "";

    public override bool Equals(object? obj) => obj is ValueEqualityItem other && other.Key == Key;

    public override int GetHashCode() => Key.GetHashCode();
}
