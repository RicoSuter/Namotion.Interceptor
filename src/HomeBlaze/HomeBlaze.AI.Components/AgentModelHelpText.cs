using HomeBlaze.AI.Agents;

namespace HomeBlaze.AI.Components;

/// <summary>The helper text and requirement of an agent's model field for its selected provider.</summary>
internal static class AgentModelHelpText
{
    /// <summary>Describes what an empty model field means with <paramref name="provider"/>, null when none is selected.</summary>
    public static string Format(ILlmProvider? provider, string? providerTitle) => provider switch
    {
        null => "Select a provider first.",
        { Model: { Length: > 0 } model } => $"Empty: {model} from {providerTitle}.",
        { RequiresModel: true } => $"Required: {providerTitle} has no default model.",
        _ => $"Empty: the default of {providerTitle}."
    };

    /// <summary>
    /// Gets whether the agent must set a model: the provider requires one and has no default. False without a provider.
    /// </summary>
    public static bool IsModelMissing(ILlmProvider? provider, string? model) =>
        provider is { RequiresModel: true } && string.IsNullOrWhiteSpace(provider.Model) && string.IsNullOrWhiteSpace(model);
}
