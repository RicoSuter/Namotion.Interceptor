using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.AI.Agents;

/// <summary>What a backend gets from its agent. Paths are those of the agent's current start.</summary>
public sealed class AgentBackendContext
{
    private readonly Func<string?> _getSessionPath;
    private readonly Func<string, Task> _appendDivider;
    private readonly Func<string> _getWorkingDirectory;
    private readonly Func<string?> _getTitle;
    private readonly ITitleProvider _agent;

    internal AgentBackendContext(
        ITitleProvider agent,
        AgentServices services,
        ILogger logger,
        Func<string?> getSessionPath,
        Func<string> getWorkingDirectory,
        Func<string?> getTitle,
        Func<string, Task> appendDivider)
    {
        _agent = agent;
        Services = services;
        Logger = logger;
        _getSessionPath = getSessionPath;
        _getWorkingDirectory = getWorkingDirectory;
        _getTitle = getTitle;
        _appendDivider = appendDivider;
    }

    /// <summary>The services shared by agents.</summary>
    public AgentServices Services { get; }

    /// <summary>The agent's logger.</summary>
    public ILogger Logger { get; }

    /// <summary>The agent's title, for log messages.</summary>
    public string? Title => _getTitle();

    /// <summary>The working directory for external processes of this agent.</summary>
    public string WorkingDirectory => _getWorkingDirectory();

    /// <summary>
    /// Reads the session file of this backend's kind and parses it with <paramref name="parse"/>, which may throw
    /// <see cref="System.Text.Json.JsonException"/>; null when there is no file or it cannot be read or parsed.
    /// Failures are logged, so a damaged file only loses the chat context.
    /// </summary>
    public Task<T?> ReadSessionAsync<T>(Func<string, T?> parse, CancellationToken cancellationToken)
        where T : class =>
        AgentStorage.TryReadJsonDataFileAsync(_getSessionPath(), parse, "a new session starts", Logger, _agent, cancellationToken);

    /// <summary>Writes the session file atomically; null deletes it. Failures are logged, not thrown.</summary>
    public Task WriteSessionAsync(string? content, CancellationToken cancellationToken) =>
        AgentStorage.TryWriteDataFileAsync(
            _getSessionPath(), content, "after a restart the agent may resume the previous session", Logger, _agent, cancellationToken);

    /// <summary>Appends a divider to the agent's timeline, for example when a session had to be restarted.</summary>
    public Task AppendDividerAsync(string text) => _appendDivider(text);
}
