---
name: guided-review
description: "Use when the maintainer wants to review a branch, a pull request, a stack of pull requests, or existing code such as a library or feature, together with you from high level to low level, or asks to walk through, discuss, challenge or interrogate code before review comments or issues are written. Not for a one-shot automated review."
argument-hint: "<branch, PR number, stack, or project or folder>"
---

# Guided review

Review code with the maintainer as a conversation: first an overview of the architecture, then one topic per turn from its design down to the details, each explained, challenged and decided together. Findings and decisions go into one file; nothing reaches GitHub without approval.

## Target

The target is one of the following. If the argument is missing or ambiguous, ask before starting.

- **Branch or PR based on `master`:** its diff against `master`.
- **Stack:** the top branch against `master`. Attribute every topic and finding to the PR that introduces it by diffing each PR as `<base>...<head>`. `gh api repos/<owner>/<repo>/stacks/<n>` lists a GitHub stack; otherwise follow the base chain with `gh pr view <n> --json baseRefName,headRefName` down to `master`.
- **One PR inside a stack:** its own diff, `<base>...<head>`. The PRs below are context only. Judge breaking changes against `master`: a change to code added lower in the stack is not a break.
- **Existing code** (a library, project, folder or feature on `master`): the code as it is, with no diff. Judge contracts, docs and tests against the code. Raise a breaking change only where a finding proposes one.

Record the head commit of every reviewed branch, and of `master`.

## 1. Overview (one turn)

1. **Architecture:** the problem the code solves, its components and what each is responsible for, the layers and seams between them (a small diagram), the main flows, and the key design decisions.
2. **Projects:** every project involved with its files and lines (for a diff: added, changed or removed, per PR for a stack), placed in the architecture.
3. **Public API:** for a diff, the diff of the `PublicApi.verified.txt` snapshots, and for projects without one, the public members of the changed files. For existing code, the current API summarized by namespace and type, not pasted.
4. **Agenda:** a numbered list of topics, ordered so each depends only on earlier ones (core libraries before applications, model before enforcement before UI). Tag each with its PR, or with its area for existing code.
5. **Verification:** propose any long-running check a topic would need, such as a benchmark, so the maintainer can agree it now; otherwise costs stay marked as not measured.
6. **Findings file:** create it (section 3) and give its path.

Record anything noticed during the overview under its topic in the file and only mention how many, instead of discussing it now. Confirm the agenda before the first topic.

## 2. One topic per turn, from design to details

1. **Purpose and design:** its role in the architecture, the decision taken, whether it is needed (the Scope rule in AGENTS.md), and the alternatives with their costs. Recommend the best design even if it costs rework, unless the maintainer limits the scope.
2. **How it works:** the mechanism and data flow with `file:line` references, a small diagram or table where it helps.
3. **Contracts:** what it promises to callers, what fails open and what fails closed, thread safety, breaking changes. For a PR, check the description's Breaking changes, Contract and Performance claims against the code and the snapshot diff; a missing or wrong claim is a finding.
4. **Behavior and edge cases:** concurrency, cost (what runs when, allocations), edge cases.
5. **Docs and tests:** library docs, user or operator docs, design docs and XML contracts are present, correct and consistent with each other and the code; tests cover the contract.
6. **Findings:** at most two or three per turn, each with options and a recommendation. Split a heavy topic across turns.

End every topic turn by stopping, also when it has no findings. Mark the topic done in the file and start the next one only after the maintainer agrees. Keep a turn as short as the topic allows: a section with nothing to say gets one line, such as "Behavior: stateless, nothing new allocated". Answer follow-up questions in place, and resolve parked items in their topic.

**Verify every claim in the code before stating it.** Measure sizes and counts instead of estimating, say what is not verified, and correct an earlier statement plainly when the code shows otherwise.

## 3. Findings file

Keep one Markdown file in a durable path outside the repository, agreed with the maintainer; a path inside it must be excluded through `$(git rev-parse --git-common-dir)/info/exclude`. Update it after every decision:

- **Reviewed commits.**
- **Topics:** the agenda as a checklist, each done topic with a one-line result and its docs check.
- **Findings:** `| # | PR or area | Where | Finding | Action | Status |`, where Action is `comment`, `issue`, `none` (discussed, no action) or `open`.
- **Decisions** (`D1`, ...) and **watch items** (`W1`, ...) that are not findings on this code.
- **Drafts:** the exact text of every `comment` and `issue`, ready to post.

## 4. Posting

- Post, open or push nothing until the maintainer says so: review comments, issues and fix branches alike. Show each PR's comments before submitting them.
- One comment per finding, never several findings in one comment. Per PR one review in "Comment" state: an inline comment where the finding's line is in that PR's diff, otherwise a review comment. Follow-ups become issues.
- For existing code there is no PR: each finding becomes its own issue, or a fix on a new branch when the maintainer asks for one.
- Before posting, fetch again. Where a head moved past its recorded commit, re-check each finding against it and update lines and drafts.
- Every draft, issue and pull request follows the Coding Style, Git Rules and Pull Requests sections of AGENTS.md.

## Common mistakes

| Mistake | Instead |
|---|---|
| Starting with details, or without an agreed agenda | Architecture, projects, public API, agenda, confirm |
| Several topics, or a long list of findings, in one turn | One topic, two or three findings, then stop |
| Claims from the PR description or memory | Read the code, then state it |
| Findings as loose notes | Table with action and status, decision recorded, draft written |
