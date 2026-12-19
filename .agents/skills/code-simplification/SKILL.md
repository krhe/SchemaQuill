---
name: code-simplification
description: Simplify touched SchemaQuill code while preserving public behavior exactly. Use for clarity refactors, readability feedback and cleanup after tests pass.
---

# Code simplification

Start with an explicit description of the behavior that must stay the same. Read callers, nearby code and existing tests. Include side effects, diagnostics, defaults, culture-sensitive formatting, ordering and supported edge cases.

## Establish a baseline

Run the focused checks before changing code. When coverage is weak, add a characterization test that captures the existing public result. For a generator, keep a baseline of the relevant output and protect existing edits to tracked examples. If the task also changes behavior, use [TDD](../tdd/SKILL.md) for that part and reach green before refactoring.

## Simplify one thing at a time

- Replace deep nesting with early returns when this preserves validation order and all diagnostics.
- Name a private helper after the rule it implements. Share it only where the rule has the same meaning.
- Prefer direct control flow over dense expressions. Preserve comments that explain format constraints or compatibility decisions.
- Remove redundant internal forwarding only after checking callers. Retain the package's public surface.

For example, a shared property selection rule may belong in model analysis. XML element names and JSON property names can have different constraints. Verify those differences before combining code that looks similar.

## Verify equivalence

Rerun the same checks after each step and compare affected outputs. Investigate changed diagnostics, ordering or escaping before proceeding. If a change requires relaxing a test or altering an expected example, examine the refactor first. Revise only your own edits and preserve concurrent work.

Stop once the requested clarity improvement is achieved. Keep unrelated fixes, dependency changes and architecture work separate. Report the checks and any behavior that could not be compared.
