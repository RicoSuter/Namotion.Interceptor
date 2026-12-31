namespace HomeBlaze.AI.Components;

/// <summary>
/// A tool of the agent edit form and settings: a graph tool the roles give the agent, or a web tool switch.
/// </summary>
/// <param name="Name">The tool name; a web tool is stored in <see cref="Agents.LlmAgent.AllowedTools"/>.</param>
/// <param name="Description">A short summary, or why a web tool is not offered; null for a graph tool without one.</param>
/// <param name="IsOffered">Whether the selected provider offers the web tool; always true for a graph tool.</param>
/// <param name="CanChangeState">Whether the tool can change state: devices, notifications or pages.</param>
/// <param name="LoadsWebContent">Whether the tool is a web tool that brings untrusted web content into the turn.</param>
/// <param name="ChangesPages">Whether the tool changes Markdown pages and documents rather than devices.</param>
internal sealed record AgentToolOption(
    string Name,
    string? Description,
    bool IsOffered,
    bool CanChangeState,
    bool LoadsWebContent = false,
    bool ChangesPages = false);
