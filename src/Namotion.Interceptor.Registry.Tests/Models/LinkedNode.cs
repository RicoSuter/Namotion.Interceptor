using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Registry.Tests.Models;

/// <summary>
/// A node linked to another node, whose derived property reads a property of that other node, so that two nodes
/// can read each other. A test gates the evaluation with <see cref="BeforeReadingOther"/>.
/// </summary>
[InterceptorSubject]
public partial class LinkedNode
{
    public partial int Value { get; set; }

    public partial LinkedNode? Other { get; set; }

    /// <summary>Runs in an evaluation of a property that reads the other node, before it reads it.</summary>
    public Action? BeforeReadingOther { get; set; }

    [Derived]
    public int OtherValue => ReadOtherValue();

    /// <summary>Reads <see cref="Value"/> of the other node after <see cref="BeforeReadingOther"/>.</summary>
    private int ReadOtherValue()
    {
        var other = Other;
        BeforeReadingOther?.Invoke();
        return other?.Value ?? 0;
    }
}
