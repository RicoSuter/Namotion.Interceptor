namespace HomeBlaze.AI.Agents;

/// <summary>
/// The session of one agent with one provider. The agent calls its members under its turn gate, never concurrently,
/// and drops the backend when it stops or its provider changes.
/// </summary>
public interface IAgentBackend
{
    /// <summary>Executes one turn.</summary>
    /// <exception cref="AgentTurnException">The turn failed with a known failure kind.</exception>
    Task<AgentTurnResult> ExecuteTurnAsync(AgentTurnRequest request, IProgress<AgentTurnUpdate> progress, CancellationToken cancellationToken);

    /// <summary>Discards the chat session.</summary>
    Task ResetSessionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Called after the answer of a chat turn is recorded and the agent is no longer busy, before the next turn and
    /// outside the turn timeout; for upkeep such as summarizing the chat session. A stop of the agent waits for it.
    /// </summary>
    /// <remarks>An exception is logged as a warning, so it must not carry secrets, and does not change the recorded turn.</remarks>
    Task OnChatTurnCompletedAsync(CancellationToken cancellationToken);
}
