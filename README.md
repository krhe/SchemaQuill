# <img src="assets/schemaquill.png" alt="" width="40" height="40" align="top"> SchemaQuill

SchemaQuill generates XML and JSON schemas and human-readable reference documentation from annotated C# classes and properties. Inspired by literate programming, it keeps explanations and examples close to the model. The same annotations drive serialization and validation.

See the [Person model](examples/Person/Person.cs), its [Markdown source](examples/Person/person.md) and the [generated reference](examples/Person/generated/person.md). For example, `Person.Contact` appears as the XML attribute `preferred-contact` and the JSON property `contact`.

## Quick start

Use the .NET 10 SDK. From a .NET 10 console project, add a project reference to [SchemaQuill.csproj](src/SchemaQuill/SchemaQuill.csproj) in this checkout. To use the local NuGet package instead, run `dotnet pack src/SchemaQuill -c Release -o artifacts/packages` at the repository root. Add that directory to your NuGet sources alongside your normal dependency feed and install `SchemaQuill`. The package includes both data formats and all four documentation renderers.

Replace `Program.cs` with the following code. The `Quill` entry point is available with a single namespace import. Existing calls through `SchemaQuill.SchemaQuill` also work.

```csharp
using System;
using System.Linq;
using SchemaQuill;

var person = new Person { Name = "Ana" };
var result = Quill.For<Person>()
    .WithExample("A person", person)
    .GenerateXsd("person.xsd")
    .GenerateJsonSchema("person.schema.json")
    .GenerateMarkdown("person.md")
    .Run();

result.ThrowIfFailed();
result.WriteTo("generated");

var json = new JsonFormat();
var text = json.Write(person).Value;
Console.WriteLine(text);
var read = json.Read<Person>(text, source: "person.json", trackSource: true);
read.ThrowIfFailed();
var location = read.Sources!.Find(read.Value, nameof(Person.Name)).Single();
Console.WriteLine(location.Path);

[SchemaRoot("person"), Documentation("A person in the address book.")]
public sealed class Person
{
    [SchemaMember("name"), SchemaRequired, Documentation("Full name.")]
    public string Name { get; set; } = "";
}
```

Run the console project. It prints `{"name":"Ana"}` and the JSON Pointer `/name`. Open `generated/person.md` in the working directory to see the property table and validated XML and JSON examples.

`Run()` returns the generated text in `result.Artifacts`, keyed by relative path. Use unique paths for each output. `WriteTo` refuses a failed result, creates directories as needed and replaces existing files with matching names.

## Define a model

Use public classes with public properties and a parameterless constructor for XML. By default, each public read/write property needs either `[SchemaIgnore]` or both a mapping and an explicit presence rule.

Mapped scalars need a public setter for XML. JSON can also use parameters of a matching public constructor. Select one with `[JsonConstructor]` when several exist. An initialized mutable list can be getter-only if the serializer can populate it. Use a setter for nullable collections so a read can replace the list with null.

| Annotation | Meaning |
| --- | --- |
| `[SchemaRoot("person")]` | Sets the shared root name. The default is the CLR type name. |
| `[SchemaMember("name")]` | Sets the shared property name. Omit the argument to keep the C# name. |
| `[SchemaRequired]` or `[SchemaOptional]` | Requires the member to be present or allows it to be absent. |
| `[SchemaNullable]` | Allows an explicit JSON `null` or XML `xsi:nil` on a property that can hold null. |
| `[SchemaChoice("email", typeof(Email))]` | Declares a concrete alternative. Repeat for other alternatives on a property or collection. |

Pass the same `SchemaOptions` to `Quill.For<T>`, `Read<T>` and `Write<T>` when changing defaults. `Unmapped` controls how unannotated properties are treated. `Presence` controls the default for mapped properties without an explicit presence rule.

- **XML** uses attributes for ordinary non-nullable scalars. Set `UseXmlElements = true` to prefer elements. Use `[XmlAttribute]`, `[XmlElement]`, `[XmlArrayItem]` or `[XmlIgnore]` for XML-specific mappings. Nullable members need elements.
- **JSON** uses shared names unless overridden by `[JsonPropertyName]` or excluded with `[JsonIgnore]`. Enums use strings. Choices use a base class or interface and a discriminator property named `type` by default. Change it with `JsonDiscriminator`.

Declare every concrete alternative with `[SchemaChoice]`. Native XML attributes can rename declared alternatives. An override introducing a different subtype fails with a mapping diagnostic. JSON properties sharing a polymorphic base type must declare the same alternatives and discriminator values. JSON rejects plain `object` roots and properties. Enum names must be distinct within each format.

Use lists of named entries for key/value data. Dictionary properties produce an analysis diagnostic. Keep XML schemas self-contained in one target namespace. Use a wrapper for a nullable list or for a nullable choice with multiple alternatives. An XML element marked `xsi:nil` must still supply required attributes. Map those attributes as child elements when the containing object allows null. Use the native XML `Order` setting consistently across sibling element mappings when prescribing a sequence.

The XML provider rejects hidden base properties, custom struct members and nested collections such as jagged arrays when the serializer would bypass shared annotations. Use a named, annotated class to represent each nested level. A writable nullable list distinguishes an empty wrapper from an explicit `xsi:nil` wrapper.

Serialization is value-based. A missing optional member and an explicit null can produce the same CLR value. Writing that object again can change which members appear. The original formatting, comments and presence of default values are not preserved.

## Generate schemas and references

The [Person generation test](tests/SchemaQuill.Tests/GeneratedFilesTests.cs) produces these six files in a single job.

| Method | Example output |
| --- | --- |
| `GenerateXsd` | [XML Schema](examples/Person/generated/person.xsd) |
| `GenerateJsonSchema` | [JSON Schema Draft 2020-12](examples/Person/generated/person.schema.json) |
| `GenerateMarkdown` | [Markdown reference](examples/Person/generated/person.md) |
| `GenerateHtml` | [Standalone HTML](examples/Person/generated/person.html) |
| `GenerateHugo` | [Markdown with Hugo front matter](examples/Person/generated/person.hugo.md) |
| `GenerateLatex` | [Standalone LaTeX source](examples/Person/generated/person.tex) |

Each renderer accepts a `ReferenceView`. The default `Combined` shows mappings side by side. Choose `Xml` or `Json` for one data format, or `Model` for a reference without format mappings and serialized examples. `HugoOptions` sets the title, description and weight. Building a Hugo site or compiling LaTeX is a separate step.

The LaTeX renderer supports pipe tables, nested formatting and hyperlinks. Keep tables narrow enough to fit on one page. pdfLaTeX displays unsupported characters as Unicode code points. For broader glyph coverage, use a Unicode engine such as LuaLaTeX with appropriate fonts.

### Write documentation once

Use `[Documentation("…")]` for inline Markdown. For longer text, choose one source per type, property or enum value.

- `[DocumentationFile("person.md")]` reads a relative path under the directory passed to `WithDocumentationDirectory(directory)`.
- `[DocumentationResource("MyApp.person.md")]` loads an embedded resource from the declaring assembly.
- `[Documentation("id", "…")]` defines reusable text. Apply `[DocumentationReference("id")]` elsewhere in the model.

The first Markdown paragraph supplies the summary unless you provide `[Summary("…")]` or mark the end of a longer introduction with `<!-- DETAILED -->`. Use `<!-- format:xml -->` or `<!-- format:json -->` through `<!-- /format -->` to limit prose to the relevant views. Handwritten snippets illustrate a point. Use `WithExample(title, value)` when the example must serialize and validate against each registered format.

SchemaQuill selects the prose for each view before extracting summaries. A fenced example labeled with a registered provider ID follows the same selection rule. Other languages such as C# remain visible. XML Schema annotations and JSON Schema descriptions include individual enum values.

By default, every reachable type, mapped property and enum value needs documentation in each requested output, including schema-only jobs. A JSON-only job skips types reachable solely through JSON-ignored members. A model view includes all shared mappings. Inspect `result.Coverage` for the overall percentage and missing members. Call `WithCoverageReport()` to append counts and missing names in each reference. During drafting, `RequireCompleteDocumentation(false)` makes missing prose a warning. Broken references, unreadable files and invalid examples still fail generation.

## Validate and locate input

Use `new XmlFormat()` or `new JsonFormat()`. `Write<T>` validates the serialized text against the generated schema. `Read<T>` validates before constructing the object. Supply schema text with `schema:` or omit it to generate the schema from the model. To validate without deserializing, call `format.Validate(document, schema, source)`.

Check `Failed` and inspect `Diagnostics` to handle errors yourself. Each diagnostic has a code, severity and message, with member and source details when available. `ThrowIfFailed()` and accessing `Value` on a failed result throw `SchemaQuillException`. A document that passes schema validation can still fail CLR conversion.

Set `trackSource: true` when reading to look up original locations by object instance and C# property name. Pass a file name as `source` to label the input. Repeated items can return multiple spans. Use `Sources.GetCorrelationStatus(instance)` to distinguish a known location from an ambiguous or untracked object. Reused instances and collections that may reorder items can make a unique match impossible.

`StartLine` and `StartColumn` locate the original token. Coordinates use one-based UTF-16 columns and an exclusive end. `RawExcerpt` and `NormalizedExcerpt` retain the beginning and end within 16 KiB of UTF-8. Check `IsTruncated` before using them. Normalized text is computed lazily, so retaining a span can keep input data in memory. Treat excerpts as potentially sensitive. To reformat a complete XML document, use `new XmlFormat().Prettify(text)`.

Both providers allow 10,485,760 characters per document and schema by default. Change the limit per instance with `new XmlFormat(maxCharactersInDocument: 500_000)` or the same argument to `JsonFormat`. Use self-contained schemas. External schema fetching is disabled. XML rejects DTDs and depths above 128. JSON rejects duplicate property names. Validation warnings normally accompany successful reads. Pass `warningsAsErrors: true` to `Read<T>` to reject validation warnings before constructing the object.

## Extend SchemaQuill

`Quill.Analyze<T>()` exposes the shared model. Implement [IDataFormat](src/SchemaQuill/IDataFormat.cs) for a new mapping, schema, serializer and validator. Register it with `AddDataFormat(format)` and request its schema with `GenerateSchema(format.Id, path)`. Implement [ISourceLocator](src/SchemaQuill/SourceMap.cs) for optional source tracking. For a new reference format, implement [IDocumentationRenderer](src/SchemaQuill/ReferenceDocument.cs) and call `GenerateDocumentation(path, renderer, view)`.

Select one registered format with `GenerateDocumentation("line.md", new MarkdownRenderer(), formatId: "line")`. Use `<!-- format:line -->` through `<!-- /format -->` for prose specific to this provider. Renderers receive the identifier in `ReferenceDocument.FormatId` and any named document roots in `RootMappings`.

## Build and verify

The library uses .NET's XML APIs and System.Text.Json, JsonSchema.Net for JSON Schema validation and Markdig for Markdown processing. The tests use MSTest. From the repository root, run the full suite or just regenerate and check the Person example.

```powershell
dotnet test SchemaQuill.slnx -m:1 --disable-build-servers
dotnet test tests/SchemaQuill.Tests -m:1 --disable-build-servers --filter "FullyQualifiedName~RegeneratePersonSchemasAndReferences"
```

Both commands regenerate the tracked files in [examples/Person/generated](examples/Person/generated) locally. Set `SCHEMAQUILL_TEST_OUTPUT` to a separate directory before testing to leave them untouched. With a nonempty `CI` variable, the default destination is a `generated` directory under the test binaries. The explicit output override takes precedence. CI validates regenerated files without comparing them with the checked-in copies.

## License and attribution

SchemaQuill is [MIT licensed](LICENSE). Copyright © 2026 Kristian Hennings. Portions of the library were adapted from LabBench.Xml by Inventors' Way ApS with the owner's permission.
