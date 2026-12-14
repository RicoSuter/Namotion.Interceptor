using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking.Derived;

namespace HomeBlaze.Installation;

/// <summary>
/// An open browser tab of the installation, either anonymous or of a named client.
/// </summary>
[Description("Open browser tab of this installation")]
[DisplayName("Circuit")]
[SubjectIcon("Tab")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class HomeBlazeCircuit :
    ITitleProvider,
    IIconProvider
{
    // Not intercepted: the client holds this circuit in its Circuits, so an intercepted property holding the client
    // would attach the client as a child of its own child.
    private volatile HomeBlazeClient? _client;

    // Not intercepted: an intercepted property holding the installation would attach it as a child of its own child.
    internal HomeBlazeInstallation? Installation { get; set; }

    /// <summary>
    /// The named client of this tab, or null while the tab is anonymous.
    /// </summary>
    internal HomeBlazeClient? Client => _client;

    [State(Position = 1)]
    public partial string Id { get; internal set; }

    /// <summary>
    /// The canonical path of the named client of this tab, or null while the tab is anonymous.
    /// </summary>
    [State("Client", Position = 2)]
    [SubjectPath(typeof(HomeBlazeClient))]
    public partial string? ClientPath { get; internal set; }

    [State(Position = 3)]
    public partial DateTimeOffset ConnectedAt { get; internal set; }

    /// <summary>
    /// The remote IP address the page was loaded from, for display only, or null when unknown.
    /// </summary>
    [State(Position = 4)]
    [Category("Network")]
    public partial string? IpAddress { get; internal set; }

    /// <summary>
    /// The user agent as the browser sent it, without control characters and cut to 512 characters, or null when unknown.
    /// </summary>
    [State(Position = 5)]
    [Category("Network")]
    public partial string? UserAgent { get; internal set; }

    [Derived]
    public string? Title
    {
        get
        {
            // The client is a field, so only the client path, which changes with it, tracks a new client; the reconcile
            // recalculates the title for a change the path does not show, such as without a path resolver.
            _ = ClientPath;
            var shortId = Id[..Math.Min(4, Id.Length)];
            return Client is { } client ? $"{client.Name} ({shortId}…)" : $"Anonymous ({shortId}…)";
        }
    }

    public string IconName => "Tab";

    [Derived]
    public string? IconColor => "Success";

    public HomeBlazeCircuit()
    {
        Id = string.Empty;
        ClientPath = null;
        ConnectedAt = default;
        IpAddress = null;
        UserAgent = null;
    }

    /// <summary>
    /// Sets the named client of this tab, or null for an anonymous tab, and its path. Called by the reconcile of the
    /// installation only, after the circuit and the client are attached.
    /// </summary>
    internal void SetClient(HomeBlazeClient? client)
    {
        if (!ReferenceEquals(_client, client))
        {
            _client = client;
            new PropertyReference(this, nameof(Title)).RecalculateDerivedProperty();
        }

        ClientPath = client is null
            ? null
            : ((IInterceptorSubject)this).Context.TryGetService<ISubjectPathResolver>()?.GetPath(client, PathStyle.Canonical);
    }
}
