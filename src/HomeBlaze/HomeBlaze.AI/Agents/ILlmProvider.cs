namespace HomeBlaze.AI.Agents;

/// <summary>
/// A subject that connects agents to a language model, such as an API endpoint with its key or a local CLI. Agents
/// reference it by path and run their turns on a backend it creates for each of them.
/// </summary>
public interface ILlmProvider
{
    /// <summary>
    /// The format of the session its backends write: lowercase letters, digits and hyphens. Backends of providers with
    /// the same kind can continue each other's session; another kind starts a new one.
    /// </summary>
    string SessionKind { get; }

    /// <summary>The backend tools its backends can run, which agents enable through their allowed tools.</summary>
    IReadOnlyList<AgentBackendTool> SupportedBackendTools { get; }

    /// <summary>The model of turns whose agent sets none; null for none.</summary>
    string? Model { get; }

    /// <summary>Whether a turn needs a model from the agent or from <see cref="Model"/>.</summary>
    bool RequiresModel { get; }

    /// <summary>Raised after the provider applied changed configuration.</summary>
    /// <remarks>Raised on the thread that applied it; handlers must not block.</remarks>
    event Action? ConfigurationChanged;

    /// <summary>Creates the backend of one agent and loads its session.</summary>
    Task<IAgentBackend> CreateBackendAsync(AgentBackendContext context, CancellationToken cancellationToken);
}
