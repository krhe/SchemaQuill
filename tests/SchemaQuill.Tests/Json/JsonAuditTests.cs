using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SchemaQuill.Tests;

[TestClass]
public class JsonAuditTests
{
    private readonly JsonFormat format = new();

    public class Base
    {
        [SchemaMember, SchemaRequired] public virtual string Secret { get; set; } = "";
    }

    public class Derived : Base
    {
        [SchemaIgnore] public override string Secret { get; set; } = "private";
    }

    public class Container
    {
        [SchemaMember, SchemaOptional] public Base? Single { get; set; }
        [SchemaMember, SchemaOptional] public List<Base>? Items { get; set; }
    }

    [TestMethod]
    [DataRow("root")]
    [DataRow("member")]
    [DataRow("item")]
    public void UndeclaredSubtypesCannotSerializeIgnoredOverridesThroughABaseType(string position)
    {
        var result = position switch
        {
            "root" => format.Write<Base>(new Derived()),
            "member" => format.Write(new Container { Single = new Derived() }),
            _ => format.Write(new Container { Items = [new Derived()] })
        };
        Assert.IsTrue(result.Failed);
        var issue = result.Diagnostics.Single();
        Assert.AreEqual("SQ3003", issue.Code);
        StringAssert.Contains(issue.Message, nameof(Derived));
        StringAssert.Contains(issue.Message, nameof(Base));
    }

    public enum DuplicateColor
    {
        [JsonStringEnumMemberName("red")] Crimson,
        [JsonStringEnumMemberName("red")] Scarlet
    }

    public class ConflictingPalette
    {
        [SchemaMember, SchemaRequired] public DuplicateColor Color { get; set; }
    }

    [TestMethod]
    public void DuplicateEnumWireNamesFailConsistentlyAcrossJsonContracts()
    {
        var model = SchemaQuill.Analyze<ConflictingPalette>().Value;
        var schema = format.GenerateSchema(model);
        Assert.IsTrue(schema.Failed);
        var issue = schema.Diagnostics.Single();
        Assert.AreEqual("SQ3005", issue.Code);
        Assert.AreEqual("DuplicateColor.Scarlet", issue.Member);
        StringAssert.Contains(issue.Message, "red");
        Assert.AreEqual(issue, format.Serialize(model, new ConflictingPalette()).Diagnostics.Single());
        Assert.AreEqual(issue, format.Deserialize(model, """{"Color":"red"}""").Diagnostics.Single());
    }

    public enum Color { Red, Blue }

    public class Palette
    {
        [SchemaMember("foreground"), SchemaRequired] public Color Foreground { get; set; }
    }

    [TestMethod]
    public void EnumTypeAndFieldSummariesCoexistWithThePropertyDescription()
    {
        var model = SchemaQuill.Analyze<Palette>().Value;
        var descriptions = new Dictionary<MemberInfo, string>
        {
            [typeof(Palette).GetProperty(nameof(Palette.Foreground))!] = "Text color.",
            [typeof(Color)] = "Supported colors.",
            [typeof(Color).GetField(nameof(Color.Red))!] = "The warning color."
        };
        var schema = format.GenerateSchema(model, descriptions).Value;
        var property = JsonNode.Parse(schema)!["properties"]!["foreground"]!;
        Assert.AreEqual("Text color.", (string?)property["description"]);
        Assert.AreEqual("Supported colors.", (string?)property["allOf"]?[0]?["description"]);
        Assert.AreEqual("Red", (string?)property["enum"]![0]);
        Assert.AreEqual("The warning color.", (string?)property["oneOf"]![0]!["description"]);
        format.Validate("""{"foreground":"Blue"}""", schema).ThrowIfFailed();
        Assert.IsTrue(format.Validate("""{"foreground":"Green"}""", schema).Failed);
    }
}
