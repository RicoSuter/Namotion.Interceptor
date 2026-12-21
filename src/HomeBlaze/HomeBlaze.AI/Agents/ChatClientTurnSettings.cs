namespace HomeBlaze.AI.Agents;

/// <summary>The provider settings a chat client backend reads at the start of a turn.</summary>
/// <param name="DefaultModel">The provider's model for turns whose agent sets none.</param>
/// <param name="MaxTokens">Output token limit per model request, including thinking.</param>
/// <param name="HistoryTokenBudget">Input tokens of a chat request above which older messages are summarized; zero or less never.</param>
public readonly record struct ChatClientTurnSettings(string? DefaultModel, int MaxTokens, int HistoryTokenBudget);
