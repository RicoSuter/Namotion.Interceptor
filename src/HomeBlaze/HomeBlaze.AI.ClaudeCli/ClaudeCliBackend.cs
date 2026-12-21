using System.Text.Json;
using HomeBlaze.AI.Agents;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.AI.ClaudeCli;

/// <summary>
/// The session of one agent with the <c>claude</c> CLI; it reads the CLI path, the fallback model and the default model
/// from the provider at each turn.
/// </summary>
internal sealed class ClaudeCliBackend : IAgentBackend
{
    private readonly ClaudeCliProvider _provider;
    private readonly AgentBackendContext _context;

    // The agent calls the members of a backend under its turn gate, never concurrently.
    private string? _sessionId;

    public ClaudeCliBackend(ClaudeCliProvider provider, AgentBackendContext context)
    {
        _provider = provider;
        _context = context;
    }

    /// <summary>Loads the session id from the session file; a missing or damaged file starts a new session.</summary>
    public async Task LoadSessionAsync(CancellationToken cancellationToken)
    {
        _sessionId = await _context.ReadSessionAsync(
            json => JsonSerializer.Deserialize(json, ClaudeCliJsonContext.Default.ClaudeCliSessionFile)?.SessionId, cancellationToken);
    }

    public async Task ResetSessionAsync(CancellationToken cancellationToken)
    {
        _sessionId = null;
        await _context.WriteSessionAsync(null, cancellationToken);
    }

    public Task OnChatTurnCompletedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task<AgentTurnResult> ExecuteTurnAsync(
        AgentTurnRequest request, IProgress<AgentTurnUpdate> progress, CancellationToken cancellationToken)
    {
        var services = _context.Services;
        var endpoint = services.EndpointAddress.GetAgentEndpoint()
            ?? throw new AgentTurnException(AgentFailureKind.Transient, "The agent MCP listener is not running.");

        var cliPath = _provider.CliPath;
        var fallbackModel = _provider.FallbackModel;
        var model = string.IsNullOrWhiteSpace(request.Model) ? _provider.Model : request.Model;
        var workingDirectory = _context.WorkingDirectory;
        Directory.CreateDirectory(workingDirectory);
        using var registration = services.TokenRegistry.Register(request.Tools);
        var turnId = Guid.NewGuid().ToString("N");
        var systemPromptPath = Path.Combine(workingDirectory, ".system-prompt-" + turnId + ".md");
        var mcpConfigurationPath = Path.Combine(workingDirectory, ".mcp-" + turnId + ".json");
        var maxTurns = request.Tools.ModelRoundLimit;
        try
        {
            await OwnerOnlyFile.WriteAsync(systemPromptPath, request.SystemPrompt, cancellationToken);
            await OwnerOnlyFile.WriteAsync(mcpConfigurationPath, ClaudeCliArguments.BuildMcpConfiguration(endpoint, registration.Token), cancellationToken);

            var isChat = request.Kind == AgentTurnKind.Chat;
            var options = new ClaudeCliOptions(
                systemPromptPath,
                mcpConfigurationPath,
                string.IsNullOrWhiteSpace(model) ? null : model,
                request.Effort,
                fallbackModel,
                isChat ? _sessionId : null,
                PersistSession: isChat)
            {
                BackendTools = request.BackendTools,
                MaxTurns = maxTurns
            };

            var result = await RunCliAsync(cliPath, workingDirectory, request, options, progress, cancellationToken);
            if (isChat && _sessionId is not null && ClaudeCliFailure.IsSessionMissing(result))
            {
                await ResetSessionAsync(cancellationToken);
                await _context.AppendDividerAsync("Session restarted");
                result = await RunCliAsync(cliPath, workingDirectory, request, options with { ResumeSessionId = null }, progress, cancellationToken);
            }

            if (ClaudeCliFailure.Classify(result, maxTurns) is { } failure)
            {
                throw failure;
            }

            if (isChat)
            {
                await RememberSessionAsync(result.SessionId, cancellationToken);
            }

            return ToTurnResult(result);
        }
        finally
        {
            DeleteTurnFile(systemPromptPath);
            DeleteTurnFile(mcpConfigurationPath);
        }
    }

    // The result line holds only the text after the last tool call; the timeline keeps the whole answer.
    private static AgentTurnResult ToTurnResult(ClaudeCliRunResult result)
    {
        var finalText = result.Result?.Text ?? string.Empty;
        var text = string.IsNullOrEmpty(result.StreamedText) ? finalText : result.StreamedText;
        return new AgentTurnResult(text, result.Result?.Usage, result.RateLimit?.RateLimit) { FinalText = finalText };
    }

    private async Task RememberSessionAsync(string? sessionId, CancellationToken cancellationToken)
    {
        if (sessionId is null || sessionId == _sessionId)
        {
            return;
        }

        _sessionId = sessionId;
        await _context.WriteSessionAsync(
            JsonSerializer.Serialize(new ClaudeCliSessionFile(sessionId), ClaudeCliJsonContext.Default.ClaudeCliSessionFile),
            cancellationToken);
    }

    // Records the usage of every run on the provider, also of one that fails, such as at the turn limit.
    private async Task<ClaudeCliRunResult> RunCliAsync(
        string cliPath,
        string workingDirectory,
        AgentTurnRequest request,
        ClaudeCliOptions options,
        IProgress<AgentTurnUpdate> progress,
        CancellationToken cancellationToken)
    {
        var invocation = new ClaudeCliInvocation(cliPath, ClaudeCliArguments.Build(options), workingDirectory, request.UserMessage);
        // Built-in tool calls are recorded only when backend tools are allowed; the CLI gets no other built-in tool.
        var result = await ClaudeCliProcess.RunAsync(
            invocation, progress, request.BackendTools.Count > 0 ? request.Tools : null, _context.Logger, cancellationToken);
        _provider.RecordUsage(result.Result?.Usage);
        return result;
    }

    private void DeleteTurnFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Must not replace the turn's outcome; the file is owner-only and the token in it is revoked when the turn ends.
            _context.Logger.LogWarning(exception, "The turn file {Path} of agent {Agent} could not be deleted.", path, _context.Title);
        }
    }
}

/// <summary>The session file of a <see cref="ClaudeCliBackend"/>.</summary>
internal sealed record ClaudeCliSessionFile(string SessionId);
