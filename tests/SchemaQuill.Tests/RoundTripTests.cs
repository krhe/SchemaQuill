using System.Xml.Serialization;

namespace SchemaQuill.Tests;

[TestClass]
public class RoundTripTests
{
    [TestMethod]
    public void ASourceLocationCanIdentifyAnObjectAndItsMemberOnTheSameLine()
    {
        var person = new Person();
        var span = new SourceSpan("/person/@name", 1, 9, "name='Ana'", "example.xml");
        var map = new SourceMap();
        map.Add(person, nameof(Person.Name), span);
        Assert.AreEqual(span, map.Find(person, nameof(Person.Name)).Single());
        Assert.IsEmpty(map.Find(new Person(), nameof(Person.Name)));
        var issue = new Diagnostic("SQ4000", "Too short.", Location: span);
        StringAssert.Contains(issue.ToString(), "example.xml");
    }

    [TestMethod]
    public void ProvidersExposeMappingsForReferenceViews()
    {
        var model = SchemaQuill.Analyze<Person>().Value;
        var member = model.Types[model.Root].Members.Single();
        IDataFormat[] formats = [new XmlFormat(), new JsonFormat()];
        CollectionAssert.AreEqual(new[] { "@full-name", "name" },
            formats.Select(f => f.Map(model, member)).ToArray());
    }

    [TestMethod]
    public void JsonUsesSharedNameDespiteXmlOverride()
    {
        var model = SchemaQuill.Analyze<Person>().Value;
        var format = new JsonFormat();
        var text = format.Serialize(model, new Person { Name = "Ana" }).Value;
        StringAssert.Contains(text, "\"name\"");
        var schema = format.GenerateSchema(model).Value;
        Assert.IsTrue(format.Validate(text, schema).Success);
        Assert.IsTrue(format.Validate("{}", schema).Failed);
        Assert.AreEqual("Ana", ((Person)format.Deserialize(model, text).Value).Name);
    }

    [SchemaRoot("person")]
    public class Person
    {
        [SchemaMember("name"), XmlAttribute("full-name"), SchemaRequired]
        public string Name { get; set; } = "";
    }

    [TestMethod]
    public void XmlOverrideAgreesWithSchemaAndReader()
    {
        var model = SchemaQuill.Analyze<Person>().Value;
        var format = new XmlFormat();
        var text = format.Serialize(model, new Person { Name = "Ana" }).Value;
        StringAssert.Contains(text, "full-name=\"Ana\"");
        var schema = format.GenerateSchema(model).Value;
        Assert.IsTrue(format.Validate(text, schema).Success);
        Assert.IsTrue(format.Validate("<person name=\"Ana\"/>", schema).Failed);
        Assert.AreEqual("Ana", ((Person)format.Deserialize(model, text).Value).Name);
    }
}
