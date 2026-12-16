using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.Clients;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Installation;

/// <summary>
/// A named browser of the installation, with its open tabs in <see cref="Circuits"/>. It shows a notification as a
/// dialog in its open tabs.
/// </summary>
[Description("Named browser of this installation, which shows notifications as a dialog")]
[DisplayName("Client")]
[SubjectIcon("Devices")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class HomeBlazeClient :
    IConfigurable,
    INotificationPublisher,
    ITitleProvider,
    IIconProvider
{
    private readonly Lock _tokenLock = new();

    // The raw token is never persisted, so only the process that issued it can hand it to the open tabs of the client.
    private volatile IssuedToken? _issuedToken;

    // Not intercepted: an intercepted property holding the installation would attach it as a child of its own child.
    internal HomeBlazeInstallation? Installation { get; set; }

    private HomeBlazeInstallation RequiredInstallation =>
        Installation ?? throw new InvalidOperationException($"The client '{Title}' is not part of an installation.");

    /// <summary>
    /// The name of the client, which cannot be emptied while the client belongs to an installation.
    /// </summary>
    [Configuration]
    public partial string Name { get; set; }

    /// <summary>
    /// The SHA-256 hash of the secret token that the browsers of the named client store, or null while it has none.
    /// </summary>
    [Configuration(IsSecret = true)]
    public partial string? TokenHash { get; set; }

    [State(Position = 1)]
    public partial string Id { get; internal set; }

    [Derived]
    [State(IsDiscrete = true, Position = 3)]
    public bool IsConnected => Circuits.Count > 0;

    /// <summary>
    /// The number of open tabs of the client.
    /// </summary>
    [Derived]
    [State(Position = 4)]
    public int CircuitCount => Circuits.Count;

    [State(Position = 5)]
    public partial DateTimeOffset? LastConnected { get; internal set; }

    /// <summary>
    /// The open tabs of the client by id, the same subjects as in <see cref="HomeBlazeInstallation.Circuits"/>.
    /// </summary>
    [State(Position = 6)]
    public partial Dictionary<string, HomeBlazeCircuit> Circuits { get; internal set; }

    [Derived]
    public string? Title => Name;

    public string IconName => "Devices";

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;

    public HomeBlazeClient()
    {
        Name = string.Empty;
        TokenHash = null;
        Id = string.Empty;
        LastConnected = null;
        Circuits = new Dictionary<string, HomeBlazeCircuit>();
    }

    public Task<NotificationResult> SendNotificationAsync(Notification notification, CancellationToken cancellationToken) =>
        RequiredInstallation.SendNotificationAsync(this, notification, cancellationToken);

    [Operation(Title = "Rename", Icon = "Edit", Position = 1, RequiresAdministration = true, Description = "Names this client, which keeps it when its browser closes.")]
    public async Task RenameAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var installation = RequiredInstallation;
        installation.ThrowIfNotPartOfInstallation(this);
        Name = name.Trim();
        await installation.WriteClientConfigurationAsync(cancellationToken);
    }

    [Operation(Title = "Forget", Icon = "Delete", Position = 2, RequiresConfirmation = true, RequiresAdministration = true,
        Description = "Removes this client; its open tabs become anonymous.")]
    public Task ForgetAsync(CancellationToken cancellationToken) =>
        RequiredInstallation.ForgetClientAsync(this, cancellationToken);

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        Installation?.ReconcileClients();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Returns the token of the client while this instance issued the token of <paramref name="tokenHash"/>, otherwise null.
    /// </summary>
    internal string? GetIssuedToken(string tokenHash) =>
        _issuedToken is { } issued && issued.Hash == tokenHash ? issued.Token : null;

    // An emptied name would drop the client from the installation in memory, while the configuration editor cannot
    // save the dropped client.
    partial void OnNameChanging(ref string newValue, ref bool cancel)
    {
        if (Installation is not null && string.IsNullOrWhiteSpace(newValue))
        {
            throw new InvalidOperationException("A client needs a name; use Forget to remove it.");
        }
    }

    // Also a name set in the configuration editor reaches the tabs of the client.
    partial void OnNameChanged(string newValue)
    {
        var installation = Installation;
        if (installation is null)
        {
            // Deserialization sets the name before the token hash and before the client joins an installation.
            return;
        }

        IssueTokenIfMissing();
        installation.ReconcileClients();
    }

    /// <summary>
    /// Issues the token of the client unless it has one.
    /// </summary>
    internal void IssueTokenIfMissing()
    {
        // Under the lock, so concurrent renames issue one token.
        lock (_tokenLock)
        {
            if (TokenHash is null)
            {
                var token = ClientCircuitService.CreateClientToken();
                var issued = new IssuedToken(token, ClientCircuitService.HashClientToken(token));
                _issuedToken = issued;
                TokenHash = issued.Hash;
            }
        }
    }

    private sealed class IssuedToken(string token, string hash)
    {
        public string Token { get; } = token;

        public string Hash { get; } = hash;
    }
}
