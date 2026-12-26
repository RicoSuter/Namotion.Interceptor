using HomeBlaze.Abstractions;
using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;

namespace HomeBlaze.AI.Agents;

public partial class LlmAgent
{
    private static readonly TimeSpan RunningToolCallTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Runs a turn on the backend of the provider resolved for it and closes its tool set when it ends, so a tool call
    /// that arrives later runs nothing, then waits up to <see cref="RunningToolCallTimeout"/> for the calls still
    /// running, so the entry of the turn records them. The caller holds the turn gate.
    /// </summary>
    private async Task<AgentTurnResult> RunTurnAsync(
        AgentTurnKind kind,
        string message,
        IReadOnlyList<string> toolNames,
        AgentToolSet tools,
        IProgress<AgentTurnUpdate> progress,
        CancellationToken cancellationToken)
    {
        var turnTimeout = GetEffectiveTurnTimeout();
        CancellationTokenSource? timeout = null;
        CancellationTokenSource? turnCancellation = null;
        try
        {
            var provider = ResolveProvider();
            var backend = await GetBackendAsync(provider, cancellationToken);
            var request = CreateTurnRequest(kind, message, toolNames, tools, provider);

            // Started after the backend exists, so creating it and loading its session do not count against the turn.
            if (turnTimeout is { } limit)
            {
                timeout = new CancellationTokenSource(limit, _services.TimeProvider);
                turnCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            }

            var result = await backend.ExecuteTurnAsync(request, progress, turnCancellation?.Token ?? cancellationToken);
            if (result.RateLimit is { } rateLimit)
            {
                FiveHourUsage = rateLimit.FiveHourUtilization;
                SevenDayUsage = rateLimit.SevenDayUtilization;
            }

            return result;
        }
        catch (OperationCanceledException) when (timeout is { IsCancellationRequested: true } && !cancellationToken.IsCancellationRequested)
        {
            throw new AgentTurnException(AgentFailureKind.Transient, $"The turn did not finish within {turnTimeout}.");
        }
        finally
        {
            tools.Close();
            try
            {
                await tools.WaitForRunningCallsAsync(RunningToolCallTimeout, _services.TimeProvider, LogLateToolCall);
            }
            finally
            {
                turnCancellation?.Dispose();
                timeout?.Dispose();
            }
        }
    }

    private void LogLateToolCall(string toolName) =>
        _logger.LogWarning("A {Tool} call of agent {Agent} ended after its turn was recorded, so the timeline misses it.", toolName, Title);

    private AgentTurnRequest CreateTurnRequest(AgentTurnKind kind, string message, IReadOnlyList<string> toolNames, AgentToolSet tools, ILlmProvider provider)
    {
        var isBackground = kind == AgentTurnKind.Background;
        var backendTools = provider.SupportedBackendTools.Where(tool => toolNames.Contains(tool.Name)).ToList();
        return new AgentTurnRequest(
            kind,
            AgentPromptBuilder.BuildSystemPrompt(
                kind,
                Instructions,
                Memory.GetSnapshot(),
                backendTools.Exists(tool => tool.LoadsWebContent),
                AgentToolNames.HasMarkdownTool(toolNames),
                toolNames.Contains(HomeBlazeMcpToolProvider.InvokeOperationToolName)),
            message,
            isBackground ? BackgroundModel ?? Model : Model,
            isBackground ? BackgroundEffort ?? Effort : Effort,
            tools)
        {
            BackendTools = backendTools.ConvertAll(tool => tool.Name)
        };
    }

    /// <summary>
    /// Gets the access policy of a turn from the agent's roles and records why they cannot be used, which the
    /// end of the turn reports in the status; the turn then runs with a policy that denies everything. Each tool call of
    /// the turn gets the permissions of the agent's current roles from the current snapshot, shared with every principal
    /// of those roles, and decides with them for the whole call, so that a role removed or changed while the turn runs
    /// applies from the next call.
    /// </summary>
    private AuthorizationMcpAccessPolicy GetTurnAccessPolicy()
    {
        var (computation, roles, rolesError) = GetRolesError();
        lock (_stateLock)
        {
            StoreRolesErrorIfNewer(computation, roles, rolesError);
        }

        return new AuthorizationMcpAccessPolicy(() => PrincipalPermissions.Create(_services.AuthorizationService, Roles, PrincipalKind.NonHuman, isAdministrator: false));
    }

    /// <summary>
    /// Gets the tool names of a turn from the agent's roles as they are when the turn starts, see
    /// <see cref="AgentToolNames.Derive"/>; a tool call still asks the policy of the roles at the time of the call.
    /// </summary>
    private IReadOnlyList<string> GetTurnToolNames() =>
        AgentToolNames.Derive(_services.AuthorizationService.GetPolicy(Roles).Policy, AllowedTools);

    private AgentToolSet CreateToolSet(IReadOnlyList<string> toolNames, AuthorizationMcpAccessPolicy accessPolicy, IProgress<AgentTurnUpdate> progress)
    {
        var available = _services.ToolSource.CreateTools(accessPolicy)
            .Select(tool => WithCallScope(tool, accessPolicy))
            .ToList();
        return AgentToolSet.Create(available, toolNames, Memory.CreateUpdateTool(), MaxToolCallsPerTurn, progress);
    }

    // A backend may call tools on a flow that does not descend from RunTurnAsync, such as an HTTP request of
    // the MCP route, so each call sets the policy of the call on its own flow only. The read check of page expressions is
    // set by the method invoker of the tools, for every client.
    private static McpToolInfo WithCallScope(McpToolInfo tool, AuthorizationMcpAccessPolicy accessPolicy) => new(tool)
    {
        Handler = async (input, cancellationToken) =>
        {
            using (accessPolicy.BeginCall())
            {
                return await tool.Handler(input, cancellationToken);
            }
        }
    };

    private SynchronousProgress<AgentTurnUpdate> CreateProgress() => new(update =>
    {
        if (update is AgentTextDelta delta)
        {
            lock (_streamingLock)
            {
                _streamingText.Append(delta.Text);
            }
        }

        RaiseStateChanged();
    });

    // Also cleared before the final entry of a turn is appended, so its text never shows twice: as the entry and
    // as streamed text.
    private void ClearStreamingText()
    {
        lock (_streamingLock)
        {
            _streamingText.Clear();
        }
    }

    private DateTimeOffset BeginTurn(string statusMessage)
    {
        ClearStreamingText();
        IsBusy = true;
        lock (_stateLock)
        {
            _turnConfigurationVersion = _configurationVersion;
            SetStatusIfStarted(ServiceStatus.Running, statusMessage);
        }

        var started = _services.TimeProvider.GetUtcNow();
        LastActivityTime = started;
        return started;
    }

    /// <summary>
    /// Ends a turn; <paramref name="isIdle"/> reports the idle status once the agent is no longer busy, as does a
    /// configuration change or the end of a pause that the turn left to report.
    /// </summary>
    private void EndTurn(bool isIdle)
    {
        ClearStreamingText();

        // Cleared before the pending idle report is read, so a configuration change or the end of a pause either sees
        // the agent idle and reports itself or leaves its report to this turn.
        IsBusy = false;
        lock (_stateLock)
        {
            if (isIdle || _isIdleReportPending)
            {
                _isIdleReportPending = false;
                SetIdle();
            }
        }
    }

    private AgentTurnException ToTurnException(Exception exception)
    {
        if (exception is AgentTurnException turnException)
        {
            return turnException;
        }

        _logger.LogError(exception, "A turn of agent {Agent} failed unexpectedly.", Title);
        return new AgentTurnException(AgentFailureKind.Transient, exception.Message, innerException: exception);
    }

    private async Task HandleFailureAsync(AgentTurnException exception, AgentTimelineEntry errorEntry)
    {
        _logger.LogWarning("The turn of agent {Agent} failed: {Message}", Title, exception.Message);
        var failure = exception;
        lock (_stateLock)
        {
            if (failure.Kind == AgentFailureKind.Configuration && _configurationVersion != _turnConfigurationVersion)
            {
                // The turn may have failed on the configuration that was replaced meanwhile, so a pause until the
                // next change would outlive the fix; the failure only backs off.
                failure = new AgentTurnException(AgentFailureKind.Transient, exception.Message, innerException: exception);
            }

            _scheduler?.ReportFailure(failure);

            // The failure status written below accounts for every configuration change so far, so a pending report
            // only stands for a change after this point.
            _isIdleReportPending = false;
        }

        // Recorded before the status changes, so a reader that sees the failure status also sees the entry.
        await AppendAsync(errorEntry);
        SetFailureStatus(failure);
    }

    /// <summary>Writes the status after a failure that was reported to the scheduler.</summary>
    private void SetFailureStatus(AgentTurnException failure)
    {
        lock (_stateLock)
        {
            if (_isIdleReportPending)
            {
                // A change after the report changed the configuration error or the pause, which the end of the turn
                // reports.
                return;
            }

            if (_configurationError is { } configurationError)
            {
                // Automatic runs stay stopped until the configuration is corrected, whatever this turn did.
                SetStatusIfStarted(ServiceStatus.Error, configurationError);
                return;
            }

            var pausesRuns = failure.Kind is AgentFailureKind.Configuration or AgentFailureKind.UsageLimit;
            if (pausesRuns && _scheduler is { PauseReason: null })
            {
                // The pause already ended, for example a usage limit whose reset time had passed, and its end found
                // the agent busy and reported nothing.
                SetIdle();
                return;
            }

            SetStatusIfStarted(pausesRuns ? ServiceStatus.Unavailable : ServiceStatus.Error, failure.Message);
        }
    }

    /// <summary>
    /// The error entry of a chat turn or a failure outside a turn, with the calls of the tool set of the turn when it
    /// has one, so a change the turn made before it failed stays recorded.
    /// </summary>
    private AgentTimelineEntry CreateErrorEntry(string text, AgentToolSet? tools) => new()
    {
        Kind = AgentTimelineEntryKind.Error,
        Timestamp = _services.TimeProvider.GetUtcNow(),
        Text = text,
        ToolCalls = tools?.Calls ?? []
    };
}
