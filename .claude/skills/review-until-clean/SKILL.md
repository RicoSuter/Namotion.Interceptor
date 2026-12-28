---
name: review-until-clean
description: "Use when the maintainer asks to review a change with independent reviewer agents and fix it until nothing important remains, for a branch, a pull request, a stack of pull requests or a design or plan before implementation. Not for a quick one-pass review (use /code-review) or a conversation with the maintainer (use guided-review)."
argument-hint: "<branch, PR number, stack, or design/plan file>"
---

# Review until clean

Review a change with independent reviewer agents, fix what they find and repeat with fresh reviewers until nothing important remains. The maintainer chooses the reviewer roles; nothing is pushed without approval.

## Target

The target is one of the following. If the argument is missing or ambiguous, ask before starting.

- **Branch or PR:** its diff against its base.
- **Stack:** each PR as `<base>...<head>`, reviewed per PR; fixes go into the PR that introduced the code, and the PRs above are brought up to date as described in "Stacked Pull Requests" of AGENTS.md.
- **Design or plan:** a spec or plan file before implementation; only the design challenger and the requirements role apply.

## 1. Choose the roles

Look at the diff (or the design) and propose roles, then let the maintainer confirm or change them with one multi-select question. Each role is one independent agent.

| Role | Proposed when | Focus |
|---|---|---|
| Correctness | always | Adversarial: edge cases, failure paths, concurrency, deterministic failure (AGENTS.md Priorities and Scope); confirms suspected bugs with probe tests |
| Simplifier | always, last in each round | Less code, state and branches without changing behavior; redundant tests and docs |
| Design challenger | architecture or public API changes, or a design or plan | Attacks the approach and looks for simpler alternatives; runs before implementation when possible |
| Requirements | a spec, issue, brief or PR description exists | Every requirement in code and in real tests; description claims (breaking changes, contract, performance) match the code |
| Security | auth, secrets, file paths, deserialization, network input, loading external code | Trust boundaries, injection, path traversal, unsafe defaults |
| Performance | hot paths, allocations, locks | Allocations and CPU per call; proposes a benchmark per [Benchmarking](../../../docs/benchmarking.md) when a number is needed |
| UI/UX | Blazor components, pages, user-facing texts | Behavior in the browser, render thread, prerender, texts and docs for users |

## 2. Review

1. Brief each agent with the target, the requirements and its role, and the instruction to work read-only (builds, tests, probes and mutations only in a throwaway worktree). Agents do not read each other's findings or earlier rounds.
2. Run the roles of a round in parallel. Each reports findings ranked blocking, should-fix and nit, with `file:line`, a concrete scenario and a fix, and says explicitly when nothing is blocking.
3. Verify a reviewer's claim about framework or library behavior before acting on it, with a small probe or the source.

## 3. Fix and repeat

1. Fix blocking and should-fix findings, and nits that are cheap. Record what is left and why.
2. Every new test fails without its change; record that it was red.
3. Run the simplifier on the fixed state, then a fresh round of the chosen roles. Repeat until a round finds nothing blocking or should-fix.
4. Run the tests AGENTS.md asks for the touched projects, including E2E or integration tests where they apply.

## 4. Report

Give the maintainer, per PR: the roles that ran, the rounds, what was fixed, what was left and why, test results, and the diff size. Push, open or update pull requests only after the maintainer approves.
