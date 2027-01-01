# AGENTS.md

This file provides guidance to AI coding agents (Claude Code, Codex, GitHub Copilot) when working with code in this repository.

## Overview

Namotion.Interceptor is a .NET library for creating trackable object models through automatic property interception using C# partial properties and source generation. It enables property change tracking, derived property updates, and object graph management with zero runtime reflection.

## Priorities

When tradeoffs conflict, prefer in this order:

1. **Correctness** — documented semantics, thread-safety (no data races, no torn reads/writes), quiescent consistency (state agrees once writes settle), existing invariants hold.
2. **Performance** — minimize allocations and CPU time. Both matter; when they trade, allocations usually win (GC pressure compounds across the host).
3. **Code style / idiom** — non-idiomatic API is fine when 1 or 2 demand it (e.g., `ImmutableArray<T>` in public API instead of `IEnumerable<T>`).

## Scope

Support what real consumers need, not every combination of features. Before adding code for an edge case, check whether an application in this repository (HomeBlaze, the connectors) or a known consumer needs it; ask the maintainer when unsure.

- Consider every edge case a change adds, including ones nothing in this repository hits yet. When one is not needed, disallow it: throw a clear exception at the earliest point and document the rule. Never leave it silently wrong.
- Fail deterministically: the same code always throws, independent of timing, thread interleaving or queued work. A rule that only sometimes throws is not fail fast.
- Open a disallowed pattern up later, in its own change, when a real consumer needs it.

## Development Commands

### Build and Test
- `dotnet build src/Namotion.Interceptor.slnx` - Build entire solution
- `dotnet test src/Namotion.Interceptor.slnx --filter "Category!=Integration"` - Run unit tests (default)
- `dotnet test src/Namotion.Interceptor.slnx` - Run all tests including integration
- `dotnet pack src/Namotion.Interceptor.slnx` - Create NuGet packages

Only run integration tests when changing connector implementations (OPC UA, MQTT, WebSocket, etc.) or HomeBlaze UI — run those targeted per project, e.g.:
- `dotnet test src/Namotion.Interceptor.OpcUa.Tests`
- `dotnet test src/HomeBlaze/HomeBlaze.E2E.Tests`

Risky connector work also needs the [Connector Tester](docs/connector-tester.md), which does not run in CI and takes hours. Agree any long-running verification, that and benchmarks alike, while planning the change rather than once the branch is ready, and confirm it ran before finalizing the pull request.

### Running Samples
- `dotnet run --project src/Namotion.Interceptor.SampleConsole` - Run console sample
- `dotnet run --project src/Extensions/Namotion.Interceptor.SampleBlazor` - Run Blazor sample

### Running HomeBlaze
To try a change in HomeBlaze, start it with its own data folder and a free port, never with a real installation or its data, see [Running a Test Instance](src/HomeBlaze/HomeBlaze/Data/Files/Docs/development/test-instance.md).

### Performance Testing
- `pwsh scripts/benchmark.ps1 -Filter "*RegistryBenchmark*" -LaunchCount 3` - Compare against a base branch (`-Filter` takes several patterns)
- `pwsh scripts/benchmark.ps1 -Filter "*RegistryBenchmark*" -LocalOnly` - Absolute numbers for the current tree
- `pwsh scripts/benchmark.ps1 -Project <benchmark project .csproj> -Filter "*Benchmark*" -LocalOnly` - Benchmarks of another benchmark project, see [Benchmarking](docs/benchmarking.md)

Always read [Benchmarking](docs/benchmarking.md) before running or interpreting a benchmark.

## Architecture

### Core Components
- **Core Library**: `Namotion.Interceptor` - Base interfaces and execution engine
- **Source Generator**: `Namotion.Interceptor.Generator` - Compile-time code generation for `[InterceptorSubject]` classes
- **Extension Libraries**: Tracking, Registry, Validation, Hosting, Sources, Dynamic

### Key Design Patterns
- **Chain of Responsibility**: `IReadInterceptor`/`IWriteInterceptor` middleware chain
- **Service Container**: `IInterceptorSubjectContext` for dependency injection and coordination
- **Source Generation**: Zero runtime reflection through compile-time code generation
- **Observable Streams**: System.Reactive integration for change notifications

### Project Structure
```
src/                                  # Projects are flat here, grouped by name rather than by folder
├── Namotion.Interceptor/             # Core library with base interfaces
├── Namotion.Interceptor.Generator/   # Source generator for [InterceptorSubject]
├── Namotion.Interceptor.{Feature}/   # Libraries: Tracking, Registry, Connectors, OpcUa, AspNetCore, ...
├── Namotion.Interceptor.{X}.Tests/   # Test project per library
├── Namotion.Interceptor.{X}Sample*/  # Example applications
├── Namotion.Interceptor.Benchmark/   # BenchmarkDotNet project
└── HomeBlaze/                        # HomeBlaze application and its device libraries
docs/                                 # Feature and connector documentation
└── design/                           # Internal design documents
```

Work in `src/HomeBlaze` also follows [src/HomeBlaze/AGENTS.md](src/HomeBlaze/AGENTS.md).

## Language Requirements

This codebase requires C# 13 or later for partial properties; .NET 10's default C# 14 covers it. The `[InterceptorSubject]` attribute triggers source generation that creates interception logic at compile-time.

### Basic Usage Pattern
```csharp
[InterceptorSubject]
public partial class Person
{
    public partial string FirstName { get; set; }

    [Derived]
    public string FullName => $"{FirstName} {LastName}";
}

var context = InterceptorSubjectContext
    .Create()
    .WithFullPropertyTracking();

var person = new Person(context);
```

## Configuration Extensions

The library uses a fluent configuration API:
- `WithFullPropertyTracking()` - Enable complete change detection
- `WithRegistry()` - Enable object graph navigation
- `WithDataAnnotationValidation()` - Enable automatic validation
- `WithLifecycle()` - Enable attach/detach callbacks

## Build Configuration

- **Global Settings**: `Directory.Build.props` with nullable enabled, warnings as errors
- **Target Frameworks**: `net10.0` for every project, set once in `src/Directory.Build.props`; the Generator assembly alone targets `netstandard2.0` because compilers built on .NET Framework load it. Package versions live in `src/Directory.Packages.props`.
- **SDK**: `global.json` selects the newest installed .NET 10 SDK (`latestFeature`) and never a .NET 11 SDK, also where one is preinstalled.
- **Package Version**: released on NuGet. Breaking changes that simplify the code or improve the API are fine; do not add shims or overloads to avoid them. Ask first for behavior or contract changes. List each break with its migration step in the PR.
- **CI/CD**: GitHub Actions with xUnit testing, coverage reporting, and NuGet publishing
- **Native AOT**: full compatibility where possible is the target (#516). New code prefers static alternatives to runtime code generation and reflection, and existing sites are fixed when a change already touches them.
- **InternalsVisibleTo**: only for test and benchmark projects. A library uses another library's public API; the existing exceptions are removed when that code is touched next.

## Analyzer Policy

Sonar diagnostics (`S`-prefixed IDs) may appear as build errors under warnings-as-errors. Preserve correctness, performance, and intentional test scenarios over analyzer suggestions. Do not add complexity, allocations, or CPU overhead merely to satisfy a rule; propose a narrow, documented exception instead. Compiler errors and correctness defects still require fixes. Get user approval before adding or broadening exceptions; prior approval remains valid. Document shared exceptions and reuse guidance in [src/.editorconfig](src/.editorconfig), and findings or deferred work in the main rollout issue.

New projects reference `SonarAnalyzer.CSharp` with `PrivateAssets="all"`, as `Namotion.Interceptor.Tracking` does; Sonar is opt-in per project, not global.

## Key Dependencies

Versions are pinned in the project files, not here, so read them from there.

- Microsoft.CodeAnalysis.CSharp (source generator)
- System.Reactive (change tracking observables)
- Microsoft.Extensions.DependencyInjection.Abstractions (hosting)
- OPCFoundation.NetStandard.Opc.Ua.* (industrial integration)

## Industrial Integration Focus

The library has specialized support for:
- **OPC UA**: Industrial automation protocol integration
- **MQTT**: IoT messaging patterns
- **ASP.NET Core**: Web API exposure
- **GraphQL**: Real-time subscription support
- **Blazor**: UI data binding components

## Performance Considerations

- All interception logic generated at compile-time (no runtime reflection)
- Dedicated benchmarking with BenchmarkDotNet, see [Benchmarking](docs/benchmarking.md) for how to run a comparison and how to read one
- Recent performance optimizations focused on allocation reduction
- Observable streams for efficient change propagation

## Coding Style

- **Avoid abbreviations** in variable and parameter names unless the name is very long. Use descriptive names (e.g., `attribute` not `attr`).
- **US English spelling** in code, comments and documentation (e.g., `color`, `behavior`, `canceled`, `center`).
- **No em dashes** in docs, READMEs, or PR descriptions. Restructure into plain sentences instead.
- **No hard wrapping** in markdown. Keep a paragraph on one line instead of breaking at a column.
- **Inline comments: the why a reader cannot derive.** Length is earned by preventing a plausible wrong edit, such as a lock discipline, a pooled buffer that must not be read after release, or an ordering constraint. It is not earned by defending a decision against alternatives, which belongs in the pull request's How section or `docs/design/`. Never restate the line below.
- **XML docs state the contract**, not the reasoning. `<remarks>` is for a caveat a caller must act on.
- **One canonical location per concept**, cross-referenced. Three copies drift.
- **One class per file, no `partial` to split a class.** A class too big for one file has more than one responsibility, so extract classes instead. `partial` stays where a source generator requires it (`[InterceptorSubject]`, `[GeneratedRegex]`, `[LoggerMessage]` and the like).
- **About 5 to 10 files per folder.** Huge folders are hard to read and hold in mind, so group more files into subfolders by feature.
- **Namespaces match the folder path.**
- **No application references in the library.** Code, comments, tests and docs outside `src/HomeBlaze` never mention HomeBlaze; describe the scenario generically instead.

## Git Rules

- Never include AI attribution in commit messages, PR descriptions, or GitHub comments. This covers agent names ("Claude", "Codex", "Copilot"), `Co-Authored-By` trailers, and "Generated with" footers.

## Pull Requests

- Fill in [the pull request template](.github/pull_request_template.md). `gh pr create --body-file` bypasses it, so open the file rather than waiting to be shown it.
- Prefix the title with `fix:`, `feat:`, `perf:`, `docs:`, `refactor:`, `test:` or `chore:`.
- Apply an `area:` and a `type:` label at creation with `gh pr create --label`, choosing from `gh label list`.

### Stacked Pull Requests

Propose a stack of sequential pull requests, with the title, content and size of each, before building a change that mixes several concerns that can be reviewed separately or, as a rule of thumb, has more than about 500 lines of production code. Tests and docs do not count toward that size. In a stack:

- Every pull request builds, passes all tests, can be merged on its own and never reverts what a parent added. Prefer pull requests that bring value on their own; a cut that only makes review easier is fine.
- A pull request that leaves something half-wired starts its description with "**Merge together with #NNN.**" and says why.
- After changing or merging a lower pull request, bring the ones above up to date, by merging the lower branch into them once they are under review, or by rebasing before that. Resolve conflicts by content, and check that the top one's tree is the intended end state.

## Test Conventions

- **Naming**: `When<Condition>_Then<ExpectedBehavior>` (e.g., `WhenDepthIsZero_ThenReturnsNoChildren`)
- **Structure**: Explicit `// Arrange`, `// Act`, `// Assert` comments separating each phase (use `// Act & Assert` for exception tests)
- **No hardcoded waits**: Use `AsyncTestHelpers.WaitUntilAsync(() => condition)` or event-based synchronization (`ManualResetEventSlim`, `CountdownEvent`) instead of `Task.Delay`/`Thread.Sleep`. Hardcoded delays are either too long (slow CI) or too short (flaky CI).
- **Timing on small CI runners**: A positive wait on background work uses `TestTimeouts.Default` (the default of `AsyncTestHelpers.WaitUntilAsync`, and of the bUnit `WaitFor` helpers through `BunitWaitTimeout`), and only a check that something does not happen gets a short bound. A race participant that blocks runs through `DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync`, and a deadline is asserted on a `TimeProvider` the test advances, not with a `Stopwatch`.
- **Nothing a late thread uses is disposed early**: Prefer a `TaskCompletionSource` as a gate; an `ObjectDisposedException` on a background thread crashes the test host.
- **E2E tests act on a ready page**: Wait for the observable state that means the page handles a key or click, such as `ToBeFocusedAsync()` on the element a dialog focuses itself.

## Public API Tracking

The public API for some libraries is snapshot-tested via `PublicApiGenerator` + `Verify`. Each one's test project has a `VerifyChecksTests.PublicApi` test that compares the generated API against a checked-in `VerifyChecksTests.PublicApi.verified.txt`. When the API changes intentionally, accept the new snapshot by replacing `.verified.txt` with the test's `.received.txt` output.
