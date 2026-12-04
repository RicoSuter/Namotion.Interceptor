// The Responses client of the OpenAI SDK and its Microsoft.Extensions.AI adapter are marked experimental (OPENAI001):
// their .NET types may change in an SDK update, which then fails to compile here. The wire API itself is stable. This
// file is the only user, so the suppression stays in it.
#pragma warning disable OPENAI001

using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Responses;

namespace HomeBlaze.AI.Agents.OpenAi;

/// <summary>
/// The Responses API parts of an <see cref="OpenAiBackend"/>.
/// </summary>
internal static class OpenAiResponses
{
    /// <summary>Creates the chat client of the Responses API with <paramref name="model"/> as its default model.</summary>
    public static IChatClient CreateChatClient(OpenAIClient client, string model) =>
        client.GetResponsesClient().AsIChatClient(model);

    /// <summary>
    /// Makes the requests of <paramref name="options"/> store nothing at the provider and return the encrypted reasoning,
    /// which the client sends back with the next tool round of the turn. Returns <paramref name="options"/>.
    /// </summary>
    public static ChatOptions WithStatelessRequests(ChatOptions options)
    {
        options.RawRepresentationFactory = _ => new CreateResponseOptions
        {
            StoredOutputEnabled = false,
            IncludedProperties = { IncludedResponseProperty.ReasoningEncryptedContent }
        };
        return options;
    }
}
