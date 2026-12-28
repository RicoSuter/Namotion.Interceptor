using Microsoft.Extensions.Logging;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// What a backend gets from its agent. The session path and the working directory are those of the agent's start that
/// created the backend; the agent drops its backend at every start.
/// </summary>
public sealed class AgentBackendContext
{
    private readonly LlmAgent _agent;
    private readonly string? _sessionPath;

    internal AgentBackendContext(LlmAgent agent, string? sessionPath, string workingDirectory)
    {
        _agent = agent;
        _sessionPath = sessionPath;
        WorkingDirectory = workingDirectory;
    }

    /// <summary>The services shared by agents.</summary>
    public AgentServices Services => _agent.Services;

    /// <summary>The agent's logger.</summary>
    public ILogger Logger => _agent.Logger;

    /// <summary>The agent's title, for log messages.</summary>
    public string? Title => _agent.Title;

    /// <summary>The working directory for external processes of this agent.</summary>
    public string WorkingDirectory { get; }

    /// <summary>
    /// Reads the session file of this backend's kind and parses it with <paramref name="parse"/>, which may throw
    /// <see cref="System.Text.Json.JsonException"/>; null when there is no file or it cannot be read or parsed.
    /// Failures are logged, so a damaged file only loses the chat context.
    /// </summary>
    public Task<T?> ReadSessionAsync<T>(Func<string, T?> parse, CancellationToken cancellationToken)
        where T : class =>
        AgentStorage.TryReadJsonDataFileAsync(_sessionPath, parse, "a new session starts", Logger, _agent, cancellationToken);

    /// <summary>Writes the session file atomically; null deletes it. Failures are logged, not thrown.</summary>
    public Task WriteSessionAsync(string? content, CancellationToken cancellationToken) =>
        AgentStorage.TryWriteDataFileAsync(
            _sessionPath, content, "after a restart the agent may resume the previous session", Logger, _agent, cancellationToken);

    /// <summary>Appends a divider to the agent's timeline, for example when a session had to be restarted.</summary>
    public Task AppendDividerAsync(string text) => _agent.AppendDividerAsync(text);
}
