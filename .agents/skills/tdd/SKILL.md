---
name: tdd
description: Use test-driven development for SchemaQuill features, bug fixes and other executable changes. Drive each public behavior through one failing MSTest, a minimal implementation and refactoring while green.
---

# Test-driven development

Use this loop for library and generator behavior, including changes to executable validation. For plain prose, use the [documentation skill](../documentation-writer/SKILL.md).

## Pick one observable behavior

Read the request, nearby code under `src/SchemaQuill` and the relevant MSTests in `tests/SchemaQuill.Tests`. Identify the caller, public entry point and expected result. Choose the most important unresolved behavior first. For a bug, start with the smallest public reproduction.

For example, first prove that an annotated property has the expected name in the public analysis result. In a separate cycle, prove that the name appears in a generated schema if that is part of the task. Avoid writing a batch of tests before implementing any of them.

## Repeat for each behavior

1. **Red.** Add or adjust one descriptive test through the public interface. Run it and verify that it fails for the expected reason. Fix an incorrect filter, missing fixture or unrelated build error before drawing conclusions. If the test already passes, check that it captures the requested change.
2. **Green.** Write only enough production code to satisfy the failing test. Run the same test against the new build and check related cases. Keep the regression test.
3. **Refactor.** With tests passing, simplify only the touched code. Rerun the affected tests after each step. [Refactoring candidates](refactoring.md) can help decide when to stop.
4. Choose the next behavior based on what remains unproven.

Use [MSTest examples](tests.md) and [boundary guidance](mocking.md) for test design. When choosing a new public surface, read [interface design](interface-design.md) and [deep modules](deep-modules.md).

## Finish

Run the [relevant checks](../../../AGENTS.md#validation). Verify the intended test count and inspect regenerated examples. Generation alone cannot establish that an output is correct. Assert its meaningful content or validate it against an independent reader. Report the observed failure, passing checks and any validation gap.
