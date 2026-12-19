# Interfaces that support tests

Start from a caller's shortest useful example. A good public entry point lets the caller supply a model and inspect the result without arranging implementation details.

- Separate generation from writing to disk where the API allows it. For instance, inspect the result of `SchemaQuill.For<Person>().GenerateXsd("person.xsd").Run()` before calling `WriteTo`.
- Make the error path observable. Test a diagnostic on the result, then test `ThrowIfFailed()` independently if exception conversion is part of the change.
- Pass genuine external dependencies at their boundary. Keep model discovery and formatting decisions internal.
- Prefer a small set of explicit parameters. Avoid exposing a separate switch for each private processing step.

Check [API and interface design](../api-and-interface-design/SKILL.md) before changing an existing public contract.
