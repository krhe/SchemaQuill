# SchemaQuill local skills

Start with the [repository instructions](../../AGENTS.md). Read the relevant skill for the task.

| Task | Skill |
| --- | --- |
| Add a behavior or fix a defect through a public API, one failing MSTest at a time | [Test-driven development](tdd/SKILL.md) |
| Design a public type, annotation, serialization helper or output contract | [API and interface design](api-and-interface-design/SKILL.md) |
| Review changes, tests and generated examples for correctness and compatibility | [Code review and quality](code-review-and-quality/SKILL.md) |
| Improve readability while preserving observable behavior | [Code simplification](code-simplification/SKILL.md) |
| Isolate a failing build, test, serialization result or generated output | [Debugging and error recovery](debugging-and-error-recovery/SKILL.md) |
| Write or verify the README, examples, API documentation or agent guidance | [Documentation writer](documentation-writer/SKILL.md) |
| Verify a version-sensitive .NET API, package behavior or format rule | [Source-driven development](source-driven-development/SKILL.md) |

For a serializer defect, isolate the smallest failing model, verify any external serializer rules, then use TDD to fix it. For a prose correction, check the text against the implementation. A change to how the generator emits that prose is executable behavior.

See [validation](../../AGENTS.md#validation) for solution commands and the side effects of local generation tests.
