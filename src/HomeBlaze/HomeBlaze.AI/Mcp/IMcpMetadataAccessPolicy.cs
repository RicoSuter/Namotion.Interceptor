using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// An access policy that also decides about metadata that no write has added yet, about which
/// <see cref="IMcpAccessPolicy.IsAllowed"/> cannot be asked. With an access policy that does not implement it, the tools
/// refuse every write of metadata.
/// </summary>
public interface IMcpMetadataAccessPolicy : IMcpAccessPolicy
{
    /// <summary>
    /// Whether the client may write the metadata of the subject, or of its property <paramref name="propertyName"/>,
    /// whether or not it exists yet. It must not add anything to the subject. Asked only when there can be such
    /// metadata, see <see cref="MetadataTargets.CanHaveMetadata"/>.
    /// </summary>
    bool CanWriteMetadata(RegisteredSubject subject, string? propertyName);
}
