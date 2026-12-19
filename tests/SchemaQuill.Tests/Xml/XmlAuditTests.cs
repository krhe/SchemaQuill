using System.Xml.Linq;
using System.Xml.Serialization;

namespace SchemaQuill.Tests;

[TestClass]
public class XmlAuditTests
{
    private readonly XmlFormat xml = new();

    public enum Duplicate
    {
        One,
        [XmlEnum("One")] Two
    }

    public class EnumMember
    {
        [SchemaMember, SchemaRequired] public Duplicate Value { get; set; }
    }

    [TestMethod]
    public void DuplicateXmlEnumNamesCannotRoundTrip()
    {
        var model = SchemaQuill.Analyze<EnumMember>().Value;
        var result = xml.GenerateSchema(model);
        Assert.IsTrue(result.Failed);
        var issue = result.Diagnostics.Single();
        Assert.AreEqual("SQ2002", issue.Code);
        Assert.AreEqual("Duplicate.Two", issue.Member);
        StringAssert.Contains(issue.Message, "One");
        Assert.IsTrue(xml.Serialize(model, new EnumMember { Value = Duplicate.Two }).Failed);
    }

    public class EscapedNames
    {
        [SchemaMember("full name"), SchemaRequired] public string Name { get; set; } = "Ana";

        [SchemaMember("phone numbers"), SchemaRequired, XmlArrayItem("phone number")]
        public List<string> Phones { get; set; } = ["123"];

        [SchemaMember, SchemaRequired, SchemaChoice("primary item", typeof(Item))]
        public object Primary { get; set; } = new Item();
    }

    [TestMethod]
    public void DescriptionsUseTheEncodedWireNames()
    {
        var model = SchemaQuill.Analyze<EscapedNames>().Value;
        var text = xml.Serialize(model, new EscapedNames()).Value;
        xml.Validate(text, xml.GenerateSchema(model).Value).ThrowIfFailed();
        var root = XElement.Parse(text);
        var names = model.Types[model.Root].Members.ToDictionary(m => m.Property.Name, m => xml.Describe(model, m));
        Assert.AreEqual("@" + root.Attributes().Single().Name, names[nameof(EscapedNames.Name)]);
        var wrapper = root.Elements().First();
        Assert.AreEqual($"{wrapper.Name} / {wrapper.Elements().Single().Name}", names[nameof(EscapedNames.Phones)]);
        Assert.AreEqual(root.Elements().Last().Name.LocalName, names[nameof(EscapedNames.Primary)]);
    }

    public class GetterOnlyCollection
    {
        public GetterOnlyCollection() { }

        [System.Text.Json.Serialization.JsonConstructor]
        public GetterOnlyCollection(List<string>? tags) => Tags = tags;

        [SchemaMember, SchemaRequired, SchemaNullable] public List<string>? Tags { get; } = [];
    }

    [TestMethod]
    public void GetterOnlyCollectionsCannotBeAssignedNullByXml()
    {
        var model = SchemaQuill.Analyze<GetterOnlyCollection>().Value;
        var result = xml.GenerateSchema(model);
        Assert.IsTrue(result.Failed);
        var issue = result.Diagnostics.Single();
        Assert.AreEqual("SQ2002", issue.Code);
        Assert.AreEqual("GetterOnlyCollection.Tags", issue.Member);
        StringAssert.Contains(issue.Message, "setter");
    }

    public class FlatCollection
    {
        [SchemaMember, SchemaRequired, SchemaNullable, XmlElement("tag")]
        public List<string>? Tags { get; set; }
    }

    [TestMethod]
    public void FlatElementsCannotRepresentANullCollection()
    {
        var model = SchemaQuill.Analyze<FlatCollection>().Value;
        var result = xml.GenerateSchema(model);
        Assert.IsTrue(result.Failed);
        var issue = result.Diagnostics.Single();
        Assert.AreEqual("SQ2002", issue.Code);
        Assert.AreEqual("FlatCollection.Tags", issue.Member);
        StringAssert.Contains(issue.Suggestion, "XmlArray");
    }

    public class Item
    {
        [SchemaMember, SchemaRequired] public string Code { get; set; } = "";
    }

    public class NullableItem
    {
        [SchemaMember, SchemaRequired, SchemaNullable] public Item? Value { get; set; }
    }

    public class NullableAlternative
    {
        [SchemaMember, SchemaOptional, SchemaNullable, SchemaChoice("item", typeof(Item))]
        public object? Value { get; set; }
    }

    [TestMethod]
    public void NilCannotSatisfyRequiredAttributesOnComplexValues()
    {
        foreach (var model in new[] { SchemaQuill.Analyze<NullableItem>().Value, SchemaQuill.Analyze<NullableAlternative>().Value })
        {
            var result = xml.GenerateSchema(model);
            Assert.IsTrue(result.Failed);
            var issue = result.Diagnostics.Single();
            Assert.AreEqual("SQ2002", issue.Code);
            Assert.AreEqual(model.Root.Name + ".Value", issue.Member);
            StringAssert.Contains(issue.Message, nameof(Item.Code));
            StringAssert.Contains(issue.Suggestion, "XmlElement");
        }
        var elements = SchemaQuill.Analyze<NullableItem>(new() { UseXmlElements = true }).Value;
        var text = xml.Serialize(elements, new NullableItem()).Value;
        xml.Validate(text, xml.GenerateSchema(elements).Value).ThrowIfFailed();
    }
}
