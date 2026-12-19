using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SchemaQuill.Tests;

[TestClass]
public class JsonFormatTests
{
    private readonly JsonFormat format = new();

    public class ImmutableEntry
    {
        public ImmutableEntry() : this("", []) { }

        [JsonConstructor]
        public ImmutableEntry(string title, List<int> values) => (Title, Values) = (title, values);

        [SchemaMember("label"), SchemaRequired] public string Title { get; }
        [SchemaMember("numbers"), SchemaRequired] public List<int> Values { get; }
    }

    [TestMethod]
    public void JsonConstructorBindsRenamedGetterOnlyMembers()
    {
        const string text = """{"label":"A","numbers":[1,2]}""";
        var value = format.Read<ImmutableEntry>(text).Value;
        Assert.AreEqual("A", value.Title);
        CollectionAssert.AreEqual(new[] { 1, 2 }, value.Values);
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(text), JsonNode.Parse(format.Write(value).Value)));
    }

    public interface IUnmapped
    {
        [SchemaIgnore] string Secret { get; }
    }

    public class InterfaceValue : IUnmapped
    {
        public string Secret => "hidden";
    }

    public class InterfaceOwner
    {
        [SchemaMember, SchemaRequired] public IUnmapped Value { get; set; } = new InterfaceValue();
    }

    [TestMethod]
    public void SerializerOnlyObjectContractsCannotExposeIgnoredMembers()
    {
        var model = SchemaQuill.Analyze<InterfaceOwner>().Value;
        var output = format.Serialize(model, new InterfaceOwner());
        Assert.IsTrue(output.Failed);
        StringAssert.Contains(output.Diagnostics.Single().Message, nameof(IUnmapped));
    }

    public class ConcreteBase
    {
        [SchemaIgnore] public string Secret { get; set; } = "hidden";
    }

    public class Registered : ConcreteBase;

    public class ChoiceOwner
    {
        [SchemaMember, SchemaRequired, SchemaChoice("registered", typeof(Registered))]
        public ConcreteBase Value { get; set; } = new();
    }

    [TestMethod]
    public void ConcreteChoiceBaseCannotExposeUnanalyzedProperties()
    {
        var model = SchemaQuill.Analyze<ChoiceOwner>().Value;
        var output = format.Serialize(model, new ChoiceOwner());
        Assert.IsTrue(output.Failed);
        Assert.AreEqual("SQ3003", output.Diagnostics.Single().Code);
        format.Write(new ChoiceOwner { Value = new Registered() }).ThrowIfFailed();
    }

    [TestMethod]
    public void UntypedRootCannotSerializeASubtypeOutsideTheModel()
    {
        var model = SchemaQuill.Analyze<object>().Value;
        var issue = format.Serialize(model, new Unregistered()).Diagnostics.Single();
        Assert.AreEqual("SQ3005", issue.Code);
        Assert.AreEqual(issue, format.GenerateSchema(model).Diagnostics.Single());
    }

    public class UntypedPayload
    {
        [SchemaMember, SchemaRequired] public object Payload { get; set; } = new();
    }

    [TestMethod]
    public void UntypedValuesCannotDispatchToSerializerOnlyContracts()
    {
        var model = SchemaQuill.Analyze<UntypedPayload>().Value;
        var payload = new UntypedPayload { Payload = new Unregistered() };
        var issue = format.Serialize(model, payload).Diagnostics.Single();
        Assert.AreEqual("SQ3005", issue.Code);
        Assert.AreEqual("UntypedPayload.Payload", issue.Member);
        Assert.AreEqual(issue, format.GenerateSchema(model).Diagnostics.Single());
    }

    [JsonDerivedType(typeof(Unregistered), "other")]
    public class NativeBase : Entity;

    public class Unregistered : NativeBase
    {
        [SchemaIgnore] public string Secret { get; set; } = "hidden";
    }

    [TestMethod]
    public void NativePolymorphismCannotSerializeUnanalyzedSubtypes()
    {
        var model = SchemaQuill.Analyze<NativeBase>().Value;
        var issue = format.Serialize(model, new Unregistered()).Diagnostics.Single();
        Assert.AreEqual("SQ3005", issue.Code);
        StringAssert.Contains(issue.Message, nameof(NativeBase));
        Assert.AreEqual(issue, format.GenerateSchema(model).Diagnostics.Single());
        Assert.AreEqual(issue, format.Deserialize(model, """{"$type":"other","id":1}""").Diagnostics.Single());
    }

    public class Header
    {
        [SchemaMember("shared"), SchemaRequired, JsonPropertyName("wire")]
        public string Name { get; set; } = "";

        [SchemaMember, SchemaRequired, JsonIgnore]
        public string Ignored { get; set; } = "";

        [SchemaIgnore]
        public string Secret { get; set; } = "";
    }

    [TestMethod]
    public void NativeMappingAndExclusionsAgreeAcrossJsonContracts()
    {
        var model = SchemaQuill.Analyze<Header>().Value;
        var members = model.Types[model.Root].Members;
        Assert.AreEqual("wire", format.Map(model, members.Single(m => m.Name == "shared")));
        Assert.IsNull(format.Map(model, members.Single(m => m.Name == "Ignored")));
        var text = format.Serialize(model, new Header { Name = "Ana", Secret = "hidden" }).Value;
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse("""{"wire":"Ana"}"""), JsonNode.Parse(text)));
        var schema = format.GenerateSchema(model).Value;
        format.Validate(text, schema).ThrowIfFailed();
        Assert.IsTrue(format.Validate("""{"shared":"Ana"}""", schema).Failed);
        var header = (Header)format.Deserialize(model, """{"wire":"Ana","Secret":"no"}""").Value;
        Assert.AreEqual("Ana", header.Name);
        Assert.AreEqual("", header.Secret);
    }

    public enum Status { Active, Closed }

    public class Entity
    {
        [SchemaMember("id"), SchemaRequired] public int Id { get; set; }
    }

    public class Node : Entity
    {
        [SchemaMember("state"), SchemaOptional, SchemaNullable] public Status? State { get; set; }
        [SchemaMember("children"), SchemaOptional] public List<Node>? Children { get; set; }
        [SchemaMember("owner"), SchemaOptional] public Header? Owner { get; set; }
    }

    [TestMethod]
    public void RecursiveContractsKeepInheritedNamesEnumValuesAndOptionalNullRules()
    {
        var model = SchemaQuill.Analyze<Node>().Value;
        var schema = format.GenerateSchema(model).Value;
        const string text = """
            {"id":0,"state":"Active","children":[{"id":1,"state":null}],"owner":{"wire":"Ana"}}
            """;
        format.Validate(text, schema).ThrowIfFailed();
        var root = (Node)format.Deserialize(model, text).Value;
        Assert.AreEqual(Status.Active, root.State);
        var serialized = format.Serialize(model, root).Value;
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(text), JsonNode.Parse(serialized)), serialized);
        foreach (var invalid in new[]
        {
            """{"id":1,"state":"Unknown"}""", """{"id":1,"children":null}""",
            """{"id":1,"children":[{}]}""", """{"id":1,"owner":{}}""",
            """{"id":1,"extra":false}""", """{"id":2147483648}"""
        })
            Assert.IsTrue(format.Validate(invalid, schema).Failed, invalid);
    }

    public abstract class Animal : Entity;
    public class Dog : Animal
    {
        [SchemaMember("barks"), SchemaRequired] public bool Barks { get; set; }
    }
    public class Cat : Animal;

    public class Zoo
    {
        [SchemaMember("featured"), SchemaRequired, SchemaChoice("dog", typeof(Dog)), SchemaChoice("cat", typeof(Cat))]
        public Animal? Featured { get; set; }

        [SchemaMember("animals"), SchemaRequired, SchemaChoice("cat", typeof(Cat)), SchemaChoice("dog", typeof(Dog))]
        public List<Animal> Animals { get; } = [];
    }

    [TestMethod]
    public void ChoicesRoundTripDiscriminatorsRegardlessOfOrderInSingleAndRepeatedValues()
    {
        var model = SchemaQuill.Analyze<Zoo>(new() { JsonDiscriminator = "kind" }).Value;
        const string text = """
            {"featured":{"id":1,"barks":true,"kind":"dog"},"animals":[{"id":2,"kind":"cat"}]}
            """;
        var schema = format.GenerateSchema(model).Value;
        format.Validate(text, schema).ThrowIfFailed();
        var zoo = (Zoo)format.Deserialize(model, text).Value;
        Assert.IsInstanceOfType<Dog>(zoo.Featured);
        Assert.IsInstanceOfType<Cat>(zoo.Animals.Single());
        var output = format.Serialize(model, zoo).Value;
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(text), JsonNode.Parse(output)), output);
        Assert.IsTrue(format.Validate(text.Replace("cat", "dog"), schema).Failed);
        Assert.IsTrue(format.Validate(text.Replace("dog", "other"), schema).Failed);
        Assert.IsTrue(format.Validate(text.Replace("kind", "type"), schema).Failed);
    }

    [TestMethod]
    public void SummariesDescribeTheTypeAndItsSerializedProperties()
    {
        var model = SchemaQuill.Analyze<Header>().Value;
        var descriptions = new Dictionary<MemberInfo, string>
        {
            [typeof(Header)] = "Header description",
            [typeof(Header).GetProperty(nameof(Header.Name))!] = "Name description"
        };
        var schema = JsonNode.Parse(format.GenerateSchema(model, descriptions).Value)!;
        Assert.AreEqual("Header description", (string?)schema["description"]);
        Assert.AreEqual("Name description", (string?)schema["properties"]!["wire"]!["description"]);
    }

    [TestMethod]
    public void MalformedInputReportsOneBasedCoordinatesInCharacters()
    {
        const string text = "{\r\n  \"wire\": \"Ø\", ?}";
        var result = format.Validate(text, "{}", "bad.json");
        var issue = result.Diagnostics.Single();
        Assert.AreEqual("SQ3002", issue.Code);
        Assert.AreEqual("bad.json", issue.Location?.Source);
        Assert.AreEqual(2, issue.Location?.Line);
        Assert.AreEqual(16, issue.Location?.Column);
        StringAssert.Contains(issue.Location!.Excerpt!, "Ø");
    }

    [TestMethod]
    public void SchemaViolationIdentifiesTheNestedValueAndEscapedPointer()
    {
        const string schema = """
            {"type":"array","items":{"properties":{"a~/b":{"type":"integer"}}}}
            """;
        const string text = """
            [{},
             {"other":"å","a~/b":"NaN"}]
            """;
        var issue = format.Validate(text, schema, "nodes.json").Diagnostics.Single();
        Assert.AreEqual("SQ3001", issue.Code);
        Assert.AreEqual("nodes.json", issue.Location?.Source);
        Assert.AreEqual("/1/a~0~1b", issue.Location?.Path);
        Assert.AreEqual(2, issue.Location?.Line);
        Assert.AreEqual(22, issue.Location?.Column);
        StringAssert.Contains(issue.Message, "integer");
        Assert.AreEqual("integer", issue.Expected);
        Assert.AreEqual("string", issue.Actual);
        StringAssert.Contains(issue.Suggestion!, "integer");
        StringAssert.Contains(issue.Location!.Excerpt!, "NaN");
    }

    [TestMethod]
    public void SourceMapTracksRepeatedObjectsAndExplicitNullButOmitsAbsentProperties()
    {
        const string text = """
            {"id":1,"children":[
              {"id":2,"state":null}, {"id":3}
            ]}
            """;
        var model = SchemaQuill.Analyze<Node>().Value;
        var root = (Node)format.Deserialize(model, text).Value;

        var map = format.Locate(model, text, root, "tree.json");
        var children = map.Find(root, nameof(Node.Children));
        Assert.HasCount(2, children);
        var first = root.Children![0];
        Assert.AreEqual(children[0], map.Find(first).Single());
        Assert.AreEqual(3, children[0].Column);
        Assert.AreEqual("/children/1", children[1].Path);
        var state = map.Find(first, nameof(Node.State)).Single();
        Assert.AreEqual("/children/0/state", state.Path);
        Assert.AreEqual("tree.json", state.Source);
        Assert.AreEqual(2, state.Line);
        Assert.AreEqual(19, state.Column);
        Assert.IsEmpty(map.Find(root.Children[1], nameof(Node.State)));
    }

    [TestMethod]
    public void SchemaErrorsAreDistinctFromDocumentErrorsAndExternalRefsDoNotResolve()
    {
        foreach (var schema in new[] { "{", """{"type":"bogus"}""", """{"$ref":"https://example.invalid/test"}""" })
        {
            var result = format.Validate("{}", schema);
            Assert.AreEqual("SQ3004", result.Diagnostics.Single().Code, schema);
        }
    }

    [TestMethod]
    public void ClrConversionErrorsPointToTheInputValue()
    {
        var model = SchemaQuill.Analyze<Node>().Value;
        const string text = """
            {"id":1,
             "children":[{"id":"bad"}]}
            """;
        var issue = format.Deserialize(model, text).Diagnostics.Single();
        Assert.AreEqual("SQ3003", issue.Code);
        Assert.AreEqual("/children/0/id", issue.Location?.Path);
        Assert.AreEqual(2, issue.Location?.Line);
        Assert.AreEqual(20, issue.Location?.Column);
        StringAssert.Contains(issue.Location!.Excerpt!, "bad");
        Assert.IsTrue(format.Deserialize(model, "null").Failed);
        Assert.IsTrue(format.Deserialize(model, "{").Failed);
    }

    [TestMethod]
    public void InputLimitsApplyToSuppliedSchemasAndDocuments()
    {
        var tooLong = "{}" + new string(' ', 10 * 1024 * 1024);
        var model = SchemaQuill.Analyze<Header>().Value;
        Assert.IsTrue(format.Validate(tooLong, "{}").Failed);
        Assert.IsTrue(format.Validate("{}", tooLong).Failed);
        Assert.IsTrue(format.Deserialize(model, tooLong).Failed);
        Assert.IsTrue(format.Validate(new string('[', 65) + new string(']', 65), "{}").Failed);
        Assert.IsTrue(format.Validate("""{"wire":"A","wire":"B"}""", "{}").Failed);
    }

    public class Conflict : Entity
    {
        [SchemaMember("label"), SchemaRequired, JsonPropertyName("id")]
        public string Name { get; set; } = "";
    }

    public class HiddenConflict : Entity
    {
        [SchemaMember, SchemaRequired, JsonIgnore]
        public Conflict Hidden { get; set; } = new();
    }

    [TestMethod]
    public void ConflictsBehindIgnoredMembersDoNotAffectTheJsonContract()
    {
        var model = SchemaQuill.Analyze<HiddenConflict>().Value;
        var schema = format.GenerateSchema(model).Value;
        const string text = """{"id":7}""";
        format.Validate(text, schema).ThrowIfFailed();
        var value = (HiddenConflict)format.Deserialize(model, text).Value;
        Assert.AreEqual(7, value.Id);
        Assert.AreEqual(text, format.Serialize(model, value).Value);
    }

    [TestMethod]
    public void ConflictingJsonNamesIdentifyTheModelMember()
    {
        var model = SchemaQuill.Analyze<Conflict>().Value;
        var issue = format.GenerateSchema(model).Diagnostics.Single();
        Assert.AreEqual("SQ3005", issue.Code);
        Assert.IsNotNull(issue.Member);
        StringAssert.Contains(issue.Message, "id");
        Assert.IsTrue(format.Serialize(model, new Conflict()).Failed);
        Assert.IsTrue(format.Deserialize(model, "{}").Failed);
    }

    [TestMethod]
    public void RequiredNonNullValuesAndCyclesProduceWriteDiagnostics()
    {
        var header = SchemaQuill.Analyze<Header>().Value;
        Assert.IsTrue(format.Serialize(header, new Header { Name = null! }).Failed);
        var node = new Node { Children = [] };
        node.Children.Add(node);
        var issue = format.Serialize(SchemaQuill.Analyze<Node>().Value, node).Diagnostics.Single();
        Assert.AreEqual("SQ3003", issue.Code);
    }

    public enum Color { [JsonStringEnumMemberName("deep red")] Red, Blue }

    public class Shape
    {
        [SchemaMember("color"), SchemaRequired]
        public Color Color { get; set; }
    }

    [TestMethod]
    public void EnumValueSummariesFollowWireNamesAndKeepUndocumentedValuesValid()
    {
        var model = SchemaQuill.Analyze<Shape>().Value;
        var summaries = new Dictionary<MemberInfo, string>
        {
            [typeof(Color).GetField(nameof(Color.Red))!] = "A dark red hue."
        };
        var schema = format.GenerateSchema(model, summaries).Value;
        var color = JsonNode.Parse(schema)!["properties"]!["color"]!;
        Assert.AreEqual("deep red", (string?)color["enum"]![0]);
        var alternatives = color["oneOf"]!.AsArray();
        Assert.AreEqual("deep red", (string?)alternatives[0]!["const"]);
        Assert.AreEqual("A dark red hue.", (string?)alternatives[0]!["description"]);
        Assert.AreEqual("Blue", (string?)alternatives[1]!["const"]);
        Assert.IsNull(alternatives[1]!["description"]);
        format.Validate("""{"color":"Blue"}""", schema).ThrowIfFailed();
        format.Validate("""{"color":"deep red"}""", schema).ThrowIfFailed();
        Assert.IsTrue(format.Validate("""{"color":"Red"}""", schema).Failed);
    }

    [TestMethod]
    public void EnumNameOverrideMatchesSerializedValues()
    {
        var model = SchemaQuill.Analyze<Shape>().Value;
        var schema = format.GenerateSchema(model).Value;
        var text = format.Serialize(model, new Shape { Color = Color.Red }).Value;
        StringAssert.Contains(text, "deep red");
        format.Validate(text, schema).ThrowIfFailed();
        Assert.IsTrue(format.Validate("""{"color":"Red"}""", schema).Failed);
    }

    public class Untyped
    {
        [SchemaMember, SchemaRequired, SchemaChoice("cat", typeof(Cat))]
        public object? Pet { get; set; }
    }

    [TestMethod]
    public void UntypedChoiceExplainsTheMissingBaseType()
    {
        var model = SchemaQuill.Analyze<Untyped>().Value;
        var issue = format.GenerateSchema(model).Diagnostics.Single();
        Assert.AreEqual("SQ3005", issue.Code);
        Assert.AreEqual("Untyped.Pet", issue.Member);
    }

    public class AmbiguousZoo
    {
        [SchemaMember, SchemaRequired, SchemaChoice("dog", typeof(Dog))]
        public Animal? Featured { get; set; }

        [SchemaMember, SchemaRequired, SchemaChoice("hound", typeof(Dog))]
        public List<Animal> Group { get; set; } = [];
    }

    [TestMethod]
    public void InconsistentChoiceMappingsFailBeforeSchemaGenerationAndSerialization()
    {
        var model = SchemaQuill.Analyze<AmbiguousZoo>().Value;
        var issue = format.GenerateSchema(model).Diagnostics.Single();
        Assert.AreEqual("SQ3005", issue.Code);
        StringAssert.Contains(issue.Message, nameof(Animal));
        Assert.AreEqual(issue, format.Serialize(model, new AmbiguousZoo()).Diagnostics.Single());
        Assert.AreEqual(issue, format.Deserialize(model, "{}").Diagnostics.Single());
    }

    [TestMethod]
    public void NestedDuplicatesIdentifyWhetherTheDocumentOrSchemaIsMalformed()
    {
        const string input = """{"nodes":[{"id":1,"id":2}]}""";
        Assert.AreEqual("SQ3002", format.Validate(input, "{}").Diagnostics.Single().Code);

        const string schema = """{"properties":{"id":{"type":"number","type":"string"}}}""";
        Assert.AreEqual("SQ3004", format.Validate("{}", schema).Diagnostics.Single().Code);
    }

    [TestMethod]
    public void InvalidSchemaKeywordsAreRejectedEvenIfTheInstanceWouldPass()
    {
        foreach (var schema in new[] { "null", """{"minLength":-1}""", """{"required":["id","id"]}""" })
        {
            var result = format.Validate("""{"id":1}""", schema);
            Assert.IsTrue(result.Failed, schema);
            Assert.AreEqual("SQ3004", result.Diagnostics.Single().Code, schema);
        }
    }

    [TestMethod]
    public void MissingRequiredPropertyIdentifiesTheWireNameInAReference()
    {
        var schema = format.GenerateSchema(SchemaQuill.Analyze<Node>().Value).Value;
        var issue = format.Validate("""{"id":1,"owner":{}}""", schema).Diagnostics.Single();
        Assert.AreEqual("/owner", issue.Location?.Path);
        Assert.AreEqual("wire", issue.Expected);
        Assert.AreEqual("missing", issue.Actual);
        StringAssert.Contains(issue.Suggestion!, "wire");
    }

    public class Prepopulated
    {
        [SchemaMember("nodes"), SchemaRequired]
        public List<Node> Nodes { get; } = [new Node { Id = 123 }];
    }

    [TestMethod]
    public void SourceMapKeepsTheCollectionSpanWhenPreexistingItemsMakeIndexesAmbiguous()
    {
        var model = SchemaQuill.Analyze<Prepopulated>().Value;
        const string text = """{"nodes":[{"id":456}]}""";
        var value = (Prepopulated)format.Deserialize(model, text).Value;
        Assert.HasCount(2, value.Nodes);
        var map = format.Locate(model, text, value);
        Assert.IsEmpty(map.Find(value.Nodes[0]));
        Assert.IsEmpty(map.Find(value.Nodes[1]));
        Assert.AreEqual("/nodes", map.Find(value, nameof(Prepopulated.Nodes)).Single().Path);
    }
}
