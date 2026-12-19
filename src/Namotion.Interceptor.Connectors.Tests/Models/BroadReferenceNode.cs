using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Connectors.Tests.Models;

/// <summary>
/// Model with properties declared too broadly to say whether they hold a subject or a plain value:
/// <see cref="object"/> and a plain interface both classify as subject references, but either can
/// also hold a value that is not a subject.
/// </summary>
[InterceptorSubject]
public partial class BroadReferenceNode
{
    public partial string? Name { get; set; }

    public partial object? Payload { get; set; }

    public partial IFormattable? Formattable { get; set; }
}
