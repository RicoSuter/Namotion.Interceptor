---
title: Testing the AI Agents
navTitle: AI Agent Tests
---

# Testing the AI Agents

The tests of the [AI agents](../administration/ai-agents.md) are split by project:

| Project | Covers |
|---|---|
| `HomeBlaze.AI.Tests` | The generic agent: triggers, turn gate, backend lifetime, sessions, prompts, memory, timeline, tools and the shared Blazor helpers. It runs against `FakeProvider` and its `FakeBackend`, which are in `Agents/AgentTestContext.cs` together with `AgentTestContext`, the agent test host |
| `HomeBlaze.AI.Anthropic.Tests` | The Anthropic provider and backend against `AnthropicStubHandler`, an HTTP handler in place of the API |
| `HomeBlaze.AI.OpenAi.Tests` | The OpenAI provider and backend against `OpenAiStubHandler`, and the labels of the edit dialog |
| `HomeBlaze.AI.ClaudeCli.Tests` | The Claude CLI provider and backend against a fake `claude` script that replays recorded stream-json output (`FakeClaudeCli`, `Fixtures`) |

The agent page and the edit dialogs are covered end to end in `HomeBlaze.E2E.Tests`. The fake CLI is a shell script, so the tests that start it run only on Linux and macOS.

The helpers that several test projects use (`AgentTestContext`, `ManualTimeProvider` and `ProcessEnvironmentCollection`) live in `HomeBlaze.AI.Tests` and are linked as source files into the provider test projects that use them, so each project has its own copy of the types. `UnixFactAttribute` and `ExecutableScripts`, for the fake CLI, live in `HomeBlaze.AI.ClaudeCli.Tests`, and the end-to-end tests link `ExecutableScripts`. A provider test creates its real provider and a small agent that references it, or runs the backend directly.

Three opt-in integration tests run one real turn each and are skipped otherwise, because they spend the Claude subscription or API credits, or need a model server. All three are in the `Integration` category, one in each provider test project:

| Test | Project | Runs when |
|---|---|---|
| Claude CLI | `HomeBlaze.AI.ClaudeCli.Tests` | `HOMEBLAZE_RUN_CLAUDE_CLI_TESTS` is `1` and `claude` is on the `PATH` and logged in |
| Anthropic API | `HomeBlaze.AI.Anthropic.Tests` | `HOMEBLAZE_RUN_ANTHROPIC_API_TESTS` is `1` and `ANTHROPIC_API_KEY` holds an API key |
| OpenAI-compatible API | `HomeBlaze.AI.OpenAi.Tests` | `HOMEBLAZE_RUN_OPENAI_API_TESTS` is `1` and `OPENAI_MODEL` names a model; `OPENAI_BASE_URL` (empty for OpenAI), `OPENAI_API_KEY` and `OPENAI_API` (`Responses`, otherwise Chat Completions) as the endpoint needs |

```bash
HOMEBLAZE_RUN_CLAUDE_CLI_TESTS=1 dotnet test src/HomeBlaze/HomeBlaze.AI.ClaudeCli.Tests --filter "Category=Integration"
```

Against a local Ollama, the OpenAI test costs nothing:

```bash
HOMEBLAZE_RUN_OPENAI_API_TESTS=1 OPENAI_BASE_URL=http://localhost:11434/v1 OPENAI_MODEL=qwen3.5:9b dotnet test src/HomeBlaze/HomeBlaze.AI.OpenAi.Tests --filter "Category=Integration"
```
