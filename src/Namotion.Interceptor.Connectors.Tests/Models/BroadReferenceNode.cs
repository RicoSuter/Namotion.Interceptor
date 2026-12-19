using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace Namotion.Interceptor.Connectors.Tests.Models;

/// <summary>
/// Model with properties declared too broadly to say whether they hold a subject or a plain value:
/// <see cref="object"/> and a plain interface both classify as subject references, but either can
/// also hold a value that is not a subject.
/// </summary>
[InterceptorSubject]
public partial class BroadReferenceNode : IFormattable
{
    public partial string? Name { get; set; }

    [PropertyAttribute(nameof(Name), "Meta")]
    public partial object? Name_Meta { get; set; }

    public partial object? Payload { get; set; }

    public partial IFormattable? Formattable { get; set; }

    public string ToString(string? format, IFormatProvider? formatProvider) => Name ?? string.Empty;
}
