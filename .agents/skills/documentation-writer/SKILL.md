---
name: documentation-writer
description: Write, update or audit the SchemaQuill README, API references, examples, troubleshooting material and repository guidance. Use for evidence-based documentation changes and checks.
---

# Documentation writer

Identify the reader and the action they want to take. A package consumer needs a working call and its expected result. A contributor needs reproducible steps and the location of the source of truth.

## Check the evidence

Read the [repository instructions](../../../AGENTS.md), current text and relevant public declarations. Verify claims about current behavior against code, tests, configuration and reproducible examples. Use explicit user decisions for intended behavior. Distinguish implemented features from plans and mark uncertainty when sources disagree.

For instance, an example that explicitly sets a presence option provides no evidence about the default. Check the option declaration and a test using the default before describing it.

## Edit the right source

- Use the [README](../../../README.md) for package orientation, quick starts and links. Keep examples short and include the model annotations, options and expected output needed to follow them.
- Use API documentation for signatures, defaults, validation failures, diagnostics and side effects. Keep references consistent with the C# names.
- For generated Person examples, find the model, generation test or renderer that owns the text. Correct that source within scope and regenerate. Use [TDD](../tdd/SKILL.md) when changing executable behavior.
- Keep shared working rules in [AGENTS.md](../../../AGENTS.md) and task-specific guidance in the [skill catalog](../README.md) and its linked skills.

Preserve useful headings and existing structure. Prefer concrete paths, commands and outcomes. Explain troubleshooting from the symptom through the check to the verified remedy. Omit unsupported claims about compatibility or coverage.

## Check the result

Review the change for accuracy, relative links, heading anchors, file-name case and runnable commands. For prose alone, inspect the text and verify its technical claims. If a changed file is consumed by a generator, test or package, check the relevant consumer. Verify snippets against the current API and report any that remain untested.

Summarize what changed, the supporting evidence, checks performed and any unresolved discrepancy.
