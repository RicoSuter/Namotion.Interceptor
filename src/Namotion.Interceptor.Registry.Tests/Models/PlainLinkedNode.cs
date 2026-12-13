using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Registry.Tests.Models;

/// <summary>
/// A node linked to another node without a derived property of its own, so that a test can add one at run time
/// that reads the other node. A test gates the evaluation with <see cref="BeforeReadingOther"/>.
/// </summary>
[InterceptorSubject]
public partial class PlainLinkedNode
{
    public partial int Value { get; set; }

    public partial PlainLinkedNode? Other { get; set; }

    /// <summary>Runs in an evaluation of a property that reads the other node, before it reads it.</summary>
    public Action? BeforeReadingOther { get; set; }
}
