using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Authorization.Tests.Models;

/// <summary>A subject whose members carry opt-in tags, see <see cref="Rules.OptInTagTests"/>.</summary>
[InterceptorSubject]
public partial class Vault
{
    public partial string? Secret { get; set; }

    public partial string? Both { get; set; }

    public partial string? Plain { get; set; }
}
