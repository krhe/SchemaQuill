---
name: api-and-interface-design
description: Design and review SchemaQuill public contracts before implementation. Use for changes to annotations, options, APIs, serialization, validation, schemas, documentation formats or file output.
---

# API and interface design

## Describe the caller and the contract

Start with one realistic use of the library. Identify which C# caller, data reader, validator or documentation consumer depends on the result. Inspect the existing public surface in `src/SchemaQuill` and callers in `tests/SchemaQuill.Tests`.

For example, consider the choices and effects exposed by a generation request.

```csharp
var result = SchemaQuill.For<Person>().GenerateXsd("person.xsd").Run();
result.ThrowIfFailed();
result.WriteTo(outputDirectory);
```

Which configuration belongs to the model? Which belongs to this output? When can a diagnostic occur? What happens if a file already exists or a write fails? Check the implementation before promising any particular answer.

## Define the observable rules

- Specify allowed inputs, defaults, annotation precedence, invalid combinations and missing values. Distinguish required presence from acceptance of a null value.
- Define outputs separately, including serialized names, schema constraints, document order, links and file names as applicable. Preserve intentional differences between XML and JSON.
- Keep diagnostics, failure results and exception conversion predictable. Identify the affected input where possible. Specify partial results and side effects when multiple files are involved.
- Validate inputs at the appropriate boundary. Check output paths before writing and escape model content according to its destination format.

## Keep the surface small and compatible

Use established vocabulary and typed inputs. Hide traversal and formatting details. A new optional argument can change overload resolution, and a renamed property can break persisted data even when the consumer still compiles. Check source, binary and output compatibility separately. Call out breaking changes and their migration path before implementation. If intended behavior is unresolved, follow the [repository instructions](../../../AGENTS.md).

Use [TDD](../tdd/SKILL.md) to prove each rule. Include existing caller scenarios, invalid inputs and relevant output consumers. Update public documentation and regenerate the affected examples.
