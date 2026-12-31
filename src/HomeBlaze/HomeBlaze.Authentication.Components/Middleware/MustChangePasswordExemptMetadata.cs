namespace HomeBlaze.Authentication.Components.Middleware;

/// <summary>
/// Marks the endpoints that a person who must change their password may still reach: the pages of the app and its live
/// connection, see <see cref="AuthenticationWebExtensions.WithHomeBlazeAccountGate"/>, and the account endpoints that
/// carry it, see <see cref="MustChangePasswordMiddleware"/>.
/// </summary>
internal sealed class MustChangePasswordExemptMetadata
{
    public static MustChangePasswordExemptMetadata Instance { get; } = new();

    private MustChangePasswordExemptMetadata()
    {
    }
}
