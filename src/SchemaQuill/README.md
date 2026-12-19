# SchemaQuill

Generate XSD, JSON Schema and reference documentation from one annotated C# model. Use the same model to validate, read and write XML and JSON, and trace errors to input locations.

**Early release for .NET 10.** The public API and generated output may change before 1.0. Pin the version when generated schemas form part of a published contract.

## Install

From a .NET 10 project, run the following command.

```sh
dotnet add package SchemaQuill --version 0.1.0
```

## Generate an address book reference

Paste this example into a console application's `Program.cs`. It validates the sample against both schemas and writes three files under `generated`. You can also run the generation job from a unit test.

```csharp
using SchemaQuill;

var result = Quill.For<Person>()
    .WithExample("An entry", new Person { Name = "Ana" })
    .GenerateXsd("person.xsd")
    .GenerateJsonSchema("person.schema.json")
    .GenerateHtml("person.html")
    .Run();

result.ThrowIfFailed();
result.WriteTo("generated");

[SchemaRoot("person"), Documentation("An address book entry.")]
public sealed class Person
{
    [SchemaMember("name"), SchemaRequired, Documentation("Full name.")]
    public string Name { get; set; } = "";
}
```

Open `generated/person.html` to see the XML and JSON representations side by side. The same job can generate Markdown, Hugo Markdown and LaTeX source.

## Working with the library

- **Models** — Map or explicitly ignore public read/write properties. Declare each mapped property required or optional. Use `[SchemaNullable]` to allow explicit nulls.
- **Documentation** — Generation requires documentation for all selected types, properties and enum values by default. Use `RequireCompleteDocumentation(false)` when drafting.
- **Diagnostics** — Use `XmlFormat` or `JsonFormat` to validate, read and write data. Pass `trackSource: true` to `Read<T>` to trace objects and members to their input locations. Inspect `Diagnostics` or call `ThrowIfFailed()`.

See the [project guide](https://github.com/krhe/SchemaQuill#readme) for mapping limits and extension points, or explore the [Person model and generated files](https://github.com/krhe/SchemaQuill/tree/main/examples/Person).

## License

MIT. Copyright © 2026 Kristian Hennings. Portions of the library were adapted from LabBench.Xml by Inventors' Way ApS with the owner's permission.
