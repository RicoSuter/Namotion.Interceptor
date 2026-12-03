namespace HomeBlaze.Authentication.Blazor;

/// <summary>Marks the account endpoints that a person who must change their password may still reach, see <see cref="MustChangePasswordMiddleware"/>.</summary>
internal sealed class MustChangePasswordExemptMetadata
{
    public static MustChangePasswordExemptMetadata Instance { get; } = new();

    private MustChangePasswordExemptMetadata()
    {
    }
}
