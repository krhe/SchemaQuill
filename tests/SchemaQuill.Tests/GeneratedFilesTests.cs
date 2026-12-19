namespace SchemaQuill.Tests;

[TestClass]
public class GeneratedFilesTests
{
    [TestMethod]
    public void RegeneratePersonSchemasAndReferences()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "SchemaQuill.slnx")))
            root = root.Parent;
        Assert.IsNotNull(root);
        var directory = Path.Combine(root.FullName, "examples", "Person");
        var sample = new Examples.Person
        {
            Name = "Lea Sørensen",
            Age = 34,
            Contact = Examples.ContactMethod.Post,
            Addresses = [new() { Street = "Birkevej 8", City = "Odense" }]
        };

        var result = SchemaQuill.For<Examples.Person>()
            .WithDocumentationDirectory(directory)
            .WithExample("Mail delivery", sample)
            .GenerateXsd("person.xsd")
            .GenerateJsonSchema("person.schema.json")
            .GenerateMarkdown("person.md")
            .GenerateHugo("person.hugo.md", options: new HugoOptions("Person reference", "Mailing preferences", 10))
            .GenerateHtml("person.html")
            .GenerateLatex("person.tex")
            .Run();
        result.ThrowIfFailed();
        Assert.HasCount(6, result.Artifacts);
        Assert.AreEqual(100d, result.Coverage!.Percentage);

        var output = Environment.GetEnvironmentVariable("SCHEMAQUILL_TEST_OUTPUT");
        if (string.IsNullOrEmpty(output))
            output = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"))
                ? Path.Combine(directory, "generated")
                : Path.Combine(AppContext.BaseDirectory, "generated");
        result.WriteTo(output);

        foreach (var format in new IDataFormat[] { new XmlFormat(), new JsonFormat() })
        {
            var schemaPath = format.Id == "xml" ? "person.xsd" : "person.schema.json";
            var schema = File.ReadAllText(Path.Combine(output, schemaPath));
            var text = format.Write(sample).Value;
            var parsed = format.Read<Examples.Person>(text, schema, "person", trackSource: true);
            Assert.AreEqual("Odense", parsed.Value.Addresses.Single().City);
            var city = parsed.Sources!.Find(parsed.Value.Addresses[0], nameof(Examples.Address.City)).Single();
            Assert.AreEqual("person", city.Source);
            StringAssert.Contains(city.Path, "city");
        }
        foreach (var file in new[] { "person.md", "person.hugo.md", "person.html", "person.tex" })
        {
            var contents = File.ReadAllText(Path.Combine(output, file));
            StringAssert.Contains(contents, "Odense");
            StringAssert.Contains(contents, "Mail delivery");
            StringAssert.Contains(contents, "preferred-contact");
        }
    }
}
