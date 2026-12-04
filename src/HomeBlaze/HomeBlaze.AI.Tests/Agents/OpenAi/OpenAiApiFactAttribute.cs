using Xunit;

namespace HomeBlaze.AI.Tests.Agents.OpenAi;

/// <summary>
/// A fact that runs only when <see cref="OptInVariable"/> is set to 1 and <see cref="ModelVariable"/> names a model,
/// because it calls a real endpoint, which may spend API credits.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class OpenAiApiFactAttribute : FactAttribute
{
    /// <summary>The environment variable that opts in to running the test.</summary>
    public const string OptInVariable = "HOMEBLAZE_RUN_OPENAI_API_TESTS";

    /// <summary>The environment variable with the endpoint; empty for OpenAI.</summary>
    public const string EndpointVariable = "OPENAI_BASE_URL";

    /// <summary>The environment variable with the API key; empty for a server that needs none.</summary>
    public const string ApiKeyVariable = "OPENAI_API_KEY";

    /// <summary>The environment variable with the model, or the deployment on Azure.</summary>
    public const string ModelVariable = "OPENAI_MODEL";

    /// <summary>The environment variable that selects the Responses API with the value <c>Responses</c>; Chat Completions otherwise.</summary>
    public const string ApiVariable = "OPENAI_API";

    public OpenAiApiFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(OptInVariable) != "1")
        {
            Skip = $"Runs a real turn against an OpenAI-compatible endpoint; set {OptInVariable}=1 and {ModelVariable}, and {EndpointVariable} and {ApiKeyVariable} as the endpoint needs.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ModelVariable)))
        {
            Skip = $"{ModelVariable} is not set.";
        }
    }
}
