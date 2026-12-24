using HomeBlaze.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.AI.Agents;

public partial class LlmAgent
{
    private const string ProviderChangedText = "Provider changed";

    // Read and written only under the turn gate.
    private IAgentBackend? _backend;
    private ILlmProvider? _backendProvider;

    // The session kind of the newest backend; kept when the backend is dropped, like the usage it reported.
    private string? _previousSessionKind;

    /// <summary>The provider <see cref="ProviderPath"/> resolves to now, null when none.</summary>
    public ILlmProvider? GetProvider() => GetProvider(ProviderPath);

    /// <summary>
    /// The provider that <paramref name="path"/>, such as a provider path being edited, resolves to now, as a turn
    /// resolves <see cref="ProviderPath"/>; null when none.
    /// </summary>
    public ILlmProvider? GetProvider(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : ResolveSubject(path) as ILlmProvider;

    /// <summary>
    /// Returns the provider of the next turn, or drops the held backend and throws when none can be used; called under
    /// the turn gate at the start of each turn.
    /// </summary>
    /// <exception cref="AgentTurnException">
    /// No provider can be used: a configuration failure for an empty path, else a transient one, because a provider can
    /// appear at the path later without any event reaching the agent, such as a file that loads after the agent.
    /// </exception>
    private ILlmProvider ResolveProvider()
    {
        var path = ProviderPath;
        AgentTurnException failure;
        if (string.IsNullOrWhiteSpace(path))
        {
            failure = new AgentTurnException(AgentFailureKind.Configuration, "Set the provider of the agent.");
        }
        else
        {
            var subject = ResolveSubject(path);
            if (subject is ILlmProvider provider)
            {
                return provider;
            }

            failure = new AgentTurnException(
                AgentFailureKind.Transient, subject is null ? $"No provider at {path}." : $"{path} is not an LLM provider.");
        }

        DropBackend();
        throw failure;
    }

    private IInterceptorSubject? ResolveSubject(string path) =>
        ((IInterceptorSubject)this).Context.TryGetService<ISubjectPathResolver>()?.ResolveSubject(path.Trim(), PathStyle.Canonical);

    /// <summary>
    /// Returns the backend for <paramref name="provider"/>: the held one when it came from the same instance, else a new
    /// one, after session files of other kinds were deleted. The caller holds the turn gate.
    /// </summary>
    private async Task<IAgentBackend> GetBackendAsync(ILlmProvider provider, CancellationToken cancellationToken)
    {
        if (_backend is { } backend && ReferenceEquals(_backendProvider, provider))
        {
            return backend;
        }

        DropBackend();
        var sessionKind = provider.SessionKind;
        var sessionSuffix = AgentStorage.GetSessionSuffix(sessionKind);
        var deletedOtherKind = _storageDirectory is not null &&
            AgentStorage.DeleteOtherSessionFiles(_storageDirectory, _storageName!, sessionKind);
        if (deletedOtherKind)
        {
            await AppendDividerAsync(ProviderChangedText);
        }

        // A background-only agent, or one after New Conversation, has no session file that tells of the kind change.
        if (deletedOtherKind || (_previousSessionKind is not null && _previousSessionKind != sessionKind))
        {
            FiveHourUsage = null;
            SevenDayUsage = null;
        }

        _previousSessionKind = sessionKind;
        var context = new AgentBackendContext(this, GetStoragePath(sessionSuffix), WorkingDirectory);

        // Subscribed before the backend loads, so a configuration change meanwhile counts for the failure rule.
        provider.ConfigurationChanged += OnProviderConfigurationChanged;
        IAgentBackend created;
        try
        {
            created = await provider.CreateBackendAsync(context, cancellationToken);
        }
        catch
        {
            provider.ConfigurationChanged -= OnProviderConfigurationChanged;
            throw;
        }

        _backend = created;
        _backendProvider = provider;
        return created;
    }

    /// <summary>Drops the held backend and its subscription; the caller holds the turn gate.</summary>
    private void DropBackend()
    {
        if (_backendProvider is { } provider)
        {
            provider.ConfigurationChanged -= OnProviderConfigurationChanged;
        }

        _backend = null;
        _backendProvider = null;
    }

    // Runs on the thread that applied the provider's configuration, such as the storage worker, so it only takes the
    // state lock and never waits for other work.
    private void OnProviderConfigurationChanged()
    {
        lock (_stateLock)
        {
            // A configuration failure of a turn that ran on the replaced settings only backs off.
            _configurationVersion++;
            if (_scheduler is not { } scheduler)
            {
                return;
            }

            var previousPauseReason = scheduler.PauseReason;
            scheduler.ClearConfigurationPause();
            if (!string.Equals(previousPauseReason, scheduler.PauseReason, StringComparison.Ordinal))
            {
                if (IsBusy)
                {
                    // The running turn writes its own status until it ends, and reports this change then.
                    _isIdleReportPending = true;
                }
                else
                {
                    SetIdle();
                }
            }
        }
    }
}
