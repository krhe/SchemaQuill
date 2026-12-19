# Testing public behavior

Name each MSTest for an outcome the caller relies on. Keep the annotations and expected values close enough to read as a single scenario. Share setup only when it clarifies the behavior.

## Example

A model can expose a serialized name that differs from its C# property. Exercise that distinction through the analysis result.

```csharp
namespace SchemaQuill.Tests;

[TestClass]
public class MemberNameTests
{
    [SchemaRoot("person")]
    public class Person
    {
        [SchemaMember("full_name"), SchemaRequired]
        public string Name { get; set; } = "";
    }

    [TestMethod]
    public void AnalysisUsesTheAnnotatedMemberName()
    {
        var result = SchemaQuill.Analyze<Person>();
        result.ThrowIfFailed();

        var member = result.Value.Types[typeof(Person)].Members.Single();
        Assert.AreEqual("full_name", member.Name);
    }
}
```

This assertion survives replacing the reflection implementation. A test that counts attribute lookups would fail on a harmless caching change.

## Choose a meaningful assertion

- Parse XML and JSON when the contract concerns structure. Check exact text when spelling, escaping, whitespace or ordering itself matters.
- For a schema rule, check a valid document and the nearest invalid one. A serializer round trip can hide a shared naming mistake.
- For a failure, inspect public diagnostics such as the affected member. Match the entire message only when its wording is part of the contract.
- For generated documentation, check the relevant heading, link or escaped value. Avoid accepting an entire regenerated file without reviewing the differences.

Use [real implementations](mocking.md) and keep unrelated setup out of each test.
