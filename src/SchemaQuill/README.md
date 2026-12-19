# SchemaQuill

Use a single annotated C# model to generate XSD, JSON Schema and reader documentation in Markdown, Hugo, HTML and LaTeX. The package targets .NET 10.

Run the following code in a test to generate both schemas and a combined reference. SchemaQuill validates the example against both schemas before writing the files.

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

Use `XmlFormat` or `JsonFormat` to validate, read and write data. Pass `trackSource: true` to `Read<T>` to trace objects and members to their input locations. Inspect `Diagnostics` or call `ThrowIfFailed()` on the result.

See the [SchemaQuill repository](https://github.com/krhe/SchemaQuill) for configuration, examples, extension points and attribution.
