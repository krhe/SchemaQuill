# SchemaQuill agent instructions

When you need information or a decision from me, ask the question and wait until I answer. Do not set an automatic timeout, select a default answer, infer my choice, or continue because I am absent. Treat unanswered questions as blocking unless you explicitly state that they are non-blocking.

## Project

SchemaQuill is a .NET 10 library for generating machine-readable schemas and human-readable documentation from annotated C# types and properties.

- `SchemaQuill.slnx` contains the library in `src/SchemaQuill` and the MSTest project in `tests/SchemaQuill.Tests`.
- Keep XML and JSON serialization helpers, schema generators and documentation generators in the single SchemaQuill package. Documentation formats include Markdown, HTML, Hugo and LaTeX.
- Start with the [README](README.md) and the affected source, tests and examples. Check for more specific instructions in the directories you touch.

## Working rules

- Keep changes focused on the request. Preserve user edits, concurrent work and behavior outside the requested scope. Do not commit unless asked.
- Follow nearby C# conventions. Prefer clear names and straightforward code. Avoid unrelated restructuring and unnecessary dependencies.
- Check the public API, serialized data, schemas and documentation together when changing annotations or defaults. Surface conflicting evidence if it affects the intended behavior.
- Use the [local skill catalog](.agents/skills/README.md) to choose guidance. Read the relevant skill before working.
- For executable changes, follow [test-driven development](.agents/skills/tdd/SKILL.md). Write one failing MSTest for one public behavior, make it pass with the smallest change, then refactor while green. Repeat for the next behavior.
- For prose alone, check accuracy, commands and links. Run a direct consumer if the edited file is also input to a tool or test.

## Validation

Run commands from the repository root. Start with a focused test while iterating. Replace `TestName` with the relevant class or method and confirm the test ran.

```powershell
dotnet test tests/SchemaQuill.Tests --disable-build-servers --filter "FullyQualifiedName~TestName"
```

For a full check, run `dotnet test SchemaQuill.slnx --disable-build-servers`. To isolate restore, build and test failures, run the stages separately.

```powershell
dotnet restore SchemaQuill.slnx --disable-build-servers
dotnet build SchemaQuill.slnx --no-restore --disable-build-servers
dotnet test SchemaQuill.slnx --no-build --disable-build-servers
```

Local generation tests regenerate tracked files under `examples/Person/generated`. Check for existing edits before running them, protect that work and inspect the resulting changes. Fix the model or generator and regenerate affected examples instead of patching generated text by hand. CI does not compare the examples for drift.

Treat `bin/`, `obj/` and `TestResults/` as disposable build or test output. Report what you checked, which checks passed or failed, and any remaining gaps.
