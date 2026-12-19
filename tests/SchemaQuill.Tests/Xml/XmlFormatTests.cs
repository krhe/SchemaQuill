using System.Xml.Linq;
using System.Xml.Schema;
using System.Xml.Serialization;

namespace SchemaQuill.Tests;

[TestClass]
public class XmlFormatTests
{
    private readonly XmlFormat xml = new();

    public class PrivateRecord : BaseRecord
    {
        [SchemaIgnore] public override string Id { get; set; } = "hidden";
    }

    public class SharedBase
    {
        [SchemaMember, SchemaRequired, SchemaChoice("public", typeof(ChildRecord)), SchemaChoice("private", typeof(PrivateRecord))]
        public BaseRecord Value { get; set; } = new PrivateRecord();
    }

    [TestMethod]
    public void ConflictingOverridesCannotExposeIgnoredMembers()
    {
        var model = SchemaQuill.Analyze<SharedBase>().Value;
        var result = xml.Serialize(model, new SharedBase());
        Assert.IsTrue(result.Failed);
        StringAssert.Contains(result.Diagnostics.Single().Message, "Id");
    }

    public class BaseRecord
    {
        [SchemaMember("code"), SchemaRequired] public virtual string Id { get; set; } = "";
        [SchemaIgnore] public virtual string Secret { get; set; } = "private";
    }

    public class ChildRecord : BaseRecord
    {
        public override string Id { get; set; } = "";
        public override string Secret { get; set; } = "private";
    }

    [TestMethod]
    public void OverriddenPropertiesKeepTheirSharedContract()
    {
        var model = SchemaQuill.Analyze<ChildRecord>().Value;
        var text = xml.Serialize(model, new ChildRecord { Id = "123" }).Value;
        Assert.AreEqual("123", (string?)XElement.Parse(text).Attribute("code"));
        Assert.IsFalse(text.Contains("private", StringComparison.Ordinal));
        var schema = xml.GenerateSchema(model).Value;
        xml.Validate(text, schema).ThrowIfFailed();
        Assert.IsTrue(xml.Validate("<ChildRecord/>", schema).Failed, schema);
    }

    public class OrderedChoice
    {
        [SchemaMember, SchemaRequired, XmlElement("last", Order = 1)] public string End { get; set; } = "";

        [SchemaMember, SchemaRequired, SchemaChoice("branch", typeof(Folder)), SchemaChoice("leaf", typeof(Leaf))]
        [XmlElement("native", typeof(Leaf), Order = 0)]
        public Entry Selected { get; set; } = new Folder();
    }

    [TestMethod]
    public void PartialNativeOverridesKeepTheMemberOrder()
    {
        var model = SchemaQuill.Analyze<OrderedChoice>().Value;
        var text = xml.Serialize(model, new OrderedChoice()).Value;
        Assert.AreEqual("branch", XElement.Parse(text).Elements().First().Name.LocalName);
        xml.Validate(text, xml.GenerateSchema(model).Value).ThrowIfFailed();
    }

    public class SingleChoice
    {
        [SchemaMember("entries"), SchemaRequired, SchemaChoice("leaf", typeof(Leaf)), XmlArrayItem("child")]
        public List<Entry> Entries { get; set; } = [new Leaf()];
    }

    [TestMethod]
    public void NameOnlyOverrideIdentifiesTheSoleChoice()
    {
        var model = SchemaQuill.Analyze<SingleChoice>().Value;
        var text = xml.Serialize(model, new SingleChoice()).Value;
        Assert.IsNotNull(XElement.Parse(text).Element("entries")?.Element("child"));
        Assert.AreEqual("entries / child", xml.Describe(model, model.Types[model.Root].Members.Single()));
        xml.Validate(text, xml.GenerateSchema(model).Value).ThrowIfFailed();
    }

    [XmlRoot("root", Namespace = "urn:default")]
    public class Namespaced
    {
        [SchemaMember, SchemaRequired, XmlElement("value", Order = 1)] public string Local { get; set; } = "";
        [SchemaMember, SchemaRequired, XmlElement("value", Namespace = "urn:other", Order = 0)] public string Other { get; set; } = "";
        [SchemaMember, SchemaRequired, XmlAttribute("key")] public string Id { get; set; } = "";
        [SchemaMember, SchemaRequired, XmlAttribute("key", Namespace = "urn:other")] public string OtherId { get; set; } = "";
    }

    [TestMethod]
    public void SourceBindingsRespectQualifiedNamesAndNativeOrder()
    {
        const string input = """
            <root xmlns="urn:default" xmlns:p="urn:other" key="1"
                p:key="2">
              <p:value>other</p:value>
              <value>local</value>
            </root>
            """;
        var model = SchemaQuill.Analyze<Namespaced>().Value;
        var data = (Namespaced)xml.Deserialize(model, input).Value;
        Assert.AreEqual("local", data.Local);
        var map = xml.Locate(model, input, data);
        Assert.AreEqual(4, map.Find(data, nameof(data.Local)).Single().Line);
        Assert.AreEqual(3, map.Find(data, nameof(data.Other)).Single().Line);
        Assert.AreEqual(1, map.Find(data, nameof(data.Id)).Single().Line);
        Assert.AreEqual(2, map.Find(data, nameof(data.OtherId)).Single().Line);
    }

    [TestMethod]
    public void DescribesWrapperAndSingleItemNames()
    {
        var catalog = SchemaQuill.Analyze<Catalog>().Value;
        var items = catalog.Types[catalog.Root].Members.Single(m => m.Name == "items");
        Assert.AreEqual("items / item", xml.Describe(catalog, items));
        var queue = SchemaQuill.Analyze<QueueData>().Value;
        Assert.AreEqual("names / string", xml.Describe(queue, queue.Types[queue.Root].Members.Single()));
    }

    [TestMethod]
    public void ReportsActualXmlRootName()
    {
        foreach (var model in new[] { SchemaQuill.Analyze<Catalog>().Value, SchemaQuill.Analyze<Payload<string>>().Value })
        {
            var name = xml.RootName(model);
            var text = xml.Serialize(model, Activator.CreateInstance(model.Root)!).Value;
            Assert.AreEqual(XElement.Parse(text).Name.LocalName, name);
        }
    }

    [TestMethod]
    public void EnumValueSummariesFollowXmlEnumNames()
    {
        var model = SchemaQuill.Analyze<Item>().Value;
        var schema = xml.GenerateSchema(model, new Dictionary<System.Reflection.MemberInfo, string>
        {
            [typeof(Color).GetField(nameof(Color.Blue))!] = "Sky & sea."
        }).Value;
        XNamespace xs = XmlSchema.Namespace;
        var azure = XElement.Parse(schema).Descendants(xs + "enumeration")
            .Single(e => (string?)e.Attribute("value") == "azure");
        Assert.AreEqual("Sky & sea.", azure.Element(xs + "annotation")?.Element(xs + "documentation")?.Value);
    }

    [XmlType(AnonymousType = true)]
    public class AnonymousPayload
    {
        [SchemaMember, SchemaRequired] public string Value { get; set; } = "";
    }

    [TestMethod]
    public void MissingNamedDeclarationCannotSilentlyWeakenTheSchema()
    {
        var result = xml.GenerateSchema(SchemaQuill.Analyze<AnonymousPayload>().Value);
        Assert.IsTrue(result.Failed);
        StringAssert.Contains(result.Diagnostics.Single().Message, nameof(AnonymousPayload));
    }

    [TestMethod]
    public void InheritedSummaryCanBeSuppliedOnDeclaringType()
    {
        var model = SchemaQuill.Analyze<Leaf>().Value;
        var schema = xml.GenerateSchema(model, new Dictionary<System.Reflection.MemberInfo, string>
        {
            [typeof(Entry)] = "Base entry.",
            [typeof(Entry).GetProperty(nameof(Entry.Label))!] = "Base label."
        }).Value;
        StringAssert.Contains(schema, "Base entry.");
        StringAssert.Contains(schema, "Base label.");
    }

    public class Payload<T>
    {
        [SchemaMember("code"), SchemaRequired] public string Code { get; set; } = "";
        [SchemaMember("value"), SchemaRequired, XmlElement] public T? Value { get; set; }
    }

    [XmlRoot("envelope")]
    public class Envelope<T> : Payload<T> { }

    [TestMethod]
    public void GenericBaseMembersRetainRequirementsAndSummaries()
    {
        var model = SchemaQuill.Analyze<Envelope<string>>().Value;
        var member = model.Types[model.Root].Members.Single(m => m.Name == "value");
        var schema = xml.GenerateSchema(model, new Dictionary<System.Reflection.MemberInfo, string>
        {
            [model.Root] = "Generic envelope.",
            [member.Property] = "A payload."
        }).Value;
        xml.Validate("<envelope code='id'><value>text</value></envelope>", schema).ThrowIfFailed();
        Assert.IsTrue(xml.Validate("<envelope><value>text</value></envelope>", schema).Failed);
        Assert.IsTrue(xml.Validate("<envelope code='id'/>", schema).Failed);
        StringAssert.Contains(schema, "Generic envelope.");
        StringAssert.Contains(schema, "A payload.");
    }

    public class XmlSubset
    {
        [SchemaMember, SchemaRequired, XmlIgnore] public NullableChoice Other { get; set; } = new();
    }

    [TestMethod]
    public void XmlIgnoredSubtreesNeedNoXmlContract()
    {
        var model = SchemaQuill.Analyze<XmlSubset>().Value;
        var schema = xml.GenerateSchema(model).Value;
        xml.Validate("<XmlSubset/>", schema).ThrowIfFailed();
    }

    public class ImmutableValue
    {
        public ImmutableValue() { }

        [System.Text.Json.Serialization.JsonConstructor]
        public ImmutableValue(string text) => Text = text;

        [SchemaMember, SchemaRequired] public string Text { get; } = "";
    }

    [TestMethod]
    public void GetterOnlyScalarReportsTheMissingXmlSetter()
    {
        var model = SchemaQuill.Analyze<ImmutableValue>().Value;
        var result = xml.GenerateSchema(model);
        Assert.IsTrue(result.Failed);
        Assert.AreEqual("ImmutableValue.Text", result.Diagnostics.Single().Member);
        StringAssert.Contains(result.Diagnostics.Single().Message, "setter");
    }

    public class NullableChoice
    {
        [SchemaMember, SchemaRequired, SchemaNullable, SchemaChoice("folder", typeof(Folder)), SchemaChoice("leaf", typeof(Leaf))]
        public Entry? Selected { get; set; }
    }

    [TestMethod]
    public void NullableScalarChoicesReportTheAmbiguousNilElement()
    {
        var model = SchemaQuill.Analyze<NullableChoice>().Value;
        var result = xml.GenerateSchema(model);
        Assert.IsTrue(result.Failed);
        var issue = result.Diagnostics.Single();
        Assert.AreEqual("NullableChoice.Selected", issue.Member);
        StringAssert.Contains(issue.Message, "xsi:nil");
        Assert.IsTrue(xml.Serialize(model, new NullableChoice()).Failed);
    }

    [XmlInclude(typeof(Included))]
    public class OpenEntry { }

    public class Included : OpenEntry
    {
        [SchemaIgnore] public string Secret { get; set; } = "private";
    }

    public class NativeInclude
    {
        [SchemaMember, SchemaRequired] public OpenEntry Item { get; set; } = new Included();
    }

    [TestMethod]
    public void NativeIncludesCannotExpandTheModelsTypes()
    {
        var model = SchemaQuill.Analyze<NativeInclude>().Value;
        Assert.IsTrue(xml.Serialize(model, new NativeInclude()).Failed);
        var diagnostic = xml.GenerateSchema(model).Diagnostics.Single();
        StringAssert.Contains(diagnostic.Message, "XmlInclude");
        Assert.AreEqual("NativeInclude.Item", diagnostic.Member);
    }

    public class NativeArray
    {
        [SchemaMember, SchemaRequired, XmlArrayItem("other", typeof(Unexpected))]
        public List<Entry> Items { get; set; } = [];
    }

    [TestMethod]
    public void NativeArrayItemsRequireDeclaredAlternatives()
    {
        var model = SchemaQuill.Analyze<NativeArray>().Value;
        var result = xml.Serialize(model, new NativeArray { Items = [new Unexpected()] });
        Assert.IsTrue(result.Failed);
        Assert.AreEqual("NativeArray.Items", result.Diagnostics.Single().Member);
        Assert.IsTrue(xml.GenerateSchema(model).Failed);
    }

    public class Unexpected : Entry
    {
        [SchemaIgnore] public string Secret { get; set; } = "private";
    }

    public class NativeElement
    {
        [SchemaMember, SchemaRequired, SchemaChoice("leaf", typeof(Leaf))]
        [XmlElement("other", typeof(Unexpected))]
        public Entry? Selected { get; set; }
    }

    [TestMethod]
    public void NativeElementsCannotIntroduceUndeclaredAlternatives()
    {
        var model = SchemaQuill.Analyze<NativeElement>().Value;
        var result = xml.Serialize(model, new NativeElement { Selected = new Unexpected() });
        Assert.IsTrue(result.Failed);
        Assert.AreEqual("NativeElement.Selected", result.Diagnostics.Single().Member);
        Assert.IsTrue(xml.GenerateSchema(model).Failed);
        Assert.IsTrue(xml.Deserialize(model, "<NativeElement><other/></NativeElement>").Failed);
    }

    [XmlRoot("catalog")]
    public class Catalog
    {
        [SchemaMember, SchemaRequired, XmlElement("featured")]
        public Item? Featured { get; set; }
        [SchemaMember("items"), SchemaOptional, XmlArrayItem("item")]
        public List<Item> Items { get; } = [];
        [SchemaMember, SchemaRequired, XmlIgnore] public string Extra { get; set; } = "";
        [SchemaIgnore] public string Private { get; set; } = "";
        public string Field = "";
    }

    public enum Color { Red, [XmlEnum("azure")] Blue }

    public class Item
    {
        [SchemaMember("color"), SchemaRequired] public Color Color { get; set; }
    }

    [TestMethod]
    public void NativeOverridesApplyThroughoutTheSerializedGraph()
    {
        var model = SchemaQuill.Analyze<Catalog>().Value;
        var catalog = new Catalog { Featured = new(), Items = { new Item { Color = Color.Blue } } };
        var text = xml.Serialize(model, catalog).Value;
        var root = XElement.Parse(text);
        Assert.AreEqual("catalog", root.Name.LocalName);
        CollectionAssert.AreEqual(new[] { "featured", "items" }, root.Elements().Select(e => e.Name.LocalName).ToArray());
        Assert.AreEqual("Red", (string?)root.Element("featured")?.Attribute("color"));
        Assert.AreEqual("azure", (string?)root.Element("items")?.Element("item")?.Attribute("color"));
        Assert.AreEqual(Color.Blue, ((Catalog)xml.Deserialize(model, text).Value).Items.Single().Color);
        var members = model.Types[model.Root].Members;
        Assert.IsNull(xml.Map(model, members.Single(m => m.Name == "Extra")));
        Assert.AreEqual("featured", xml.Map(model, members.Single(m => m.Name == "Featured")));
    }

    [TestMethod]
    public void SchemaRequiresNestedElementsAndRestrictsEnums()
    {
        var model = SchemaQuill.Analyze<Catalog>().Value;
        var schema = xml.GenerateSchema(model).Value;
        const string valid = "<catalog><featured color='azure'/></catalog>";
        xml.Validate(valid, schema).ThrowIfFailed();
        Assert.IsTrue(xml.Validate("<catalog/>", schema).Failed);
        Assert.IsTrue(xml.Validate("<catalog><featured/></catalog>", schema).Failed);
        Assert.IsTrue(xml.Validate(valid.Replace("azure", "Blue"), schema).Failed);
        Assert.IsTrue(xml.Validate("<catalog><featured color='Red'/><items><item/></items></catalog>", schema).Failed);
    }

    public class Selection
    {
        [SchemaMember("label"), SchemaRequired, SchemaNullable] public string? Label { get; set; }
        [SchemaMember("count"), SchemaOptional] public int? Count { get; set; }
    }

    [TestMethod]
    public void RequiredNullableEmitsNilButOptionalNumberOmitsNull()
    {
        var model = SchemaQuill.Analyze<Selection>().Value;
        var schema = xml.GenerateSchema(model).Value;
        var text = xml.Serialize(model, new Selection()).Value;
        var root = XElement.Parse(text);
        var label = root.Element("label");
        Assert.IsNotNull(label);
        Assert.AreEqual("true", (string?)label.Attribute(XName.Get("nil", XmlSchema.InstanceNamespace)));
        Assert.IsNull(root.Element("count"));
        xml.Validate(text, schema).ThrowIfFailed();
        Assert.IsTrue(xml.Validate("<Selection/>", schema).Failed);
        root.Add(new XElement("count", new XAttribute(XName.Get("nil", XmlSchema.InstanceNamespace), true)));
        Assert.IsTrue(xml.Validate(root.ToString(), schema).Failed);
        var count = xml.Serialize(model, new Selection { Count = 5 }).Value;
        Assert.AreEqual(5, ((Selection)xml.Deserialize(model, count).Value).Count);
    }

    public abstract class Entry
    {
        [SchemaMember("label"), SchemaRequired] public string Label { get; set; } = "";
    }

    public class Leaf : Entry { }

    public class Folder : Entry
    {
        [SchemaMember("entries"), SchemaRequired, SchemaChoice("folder", typeof(Folder)), SchemaChoice("leaf", typeof(Leaf))]
        public List<Entry> Entries { get; } = [];

        [SchemaMember("selection"), SchemaOptional, SchemaChoice("picked-folder", typeof(Folder)), SchemaChoice("picked-leaf", typeof(Leaf))]
        public Entry? Selected { get; set; }
    }

    [TestMethod]
    public void ChoicesRoundTripInheritedMembersAndRecursiveLists()
    {
        var model = SchemaQuill.Analyze<Folder>().Value;
        var folder = new Folder { Entries = { new Folder(), new Leaf { Label = "nested" } }, Selected = new Leaf() };
        var text = xml.Serialize(model, folder).Value;
        var root = XElement.Parse(text);
        Assert.IsNotNull(root.Element("picked-leaf"));
        Assert.AreEqual("nested", (string?)root.Element("entries")?.Element("leaf")?.Attribute("label"));
        var schema = xml.GenerateSchema(model).Value;
        xml.Validate(text, schema).ThrowIfFailed();
        Assert.IsTrue(xml.Validate(text.Replace("label=\"nested\"", ""), schema).Failed);
        Assert.IsTrue(xml.Validate(text.Replace("picked-leaf", "unknown"), schema).Failed);
        var copy = (Folder)xml.Deserialize(model, text).Value;
        Assert.IsInstanceOfType<Folder>(copy.Entries[0]);
        Assert.IsInstanceOfType<Leaf>(copy.Selected);
    }

    [TestMethod]
    public void SchemaDocumentationFollowsTypesAndRenamedMembers()
    {
        var model = SchemaQuill.Analyze<Catalog>().Value;
        var schema = xml.GenerateSchema(model, new Dictionary<System.Reflection.MemberInfo, string>
        {
            [typeof(Catalog)] = "First & last.",
            [typeof(Catalog).GetProperty(nameof(Catalog.Featured))!] = "The <featured> item."
        }).Value;
        XNamespace xs = XmlSchema.Namespace;
        var docs = XElement.Parse(schema).Descendants(xs + "documentation").ToArray();
        CollectionAssert.AreEquivalent(new[] { "First & last.", "The <featured> item." }, docs.Select(d => d.Value).ToArray());
        Assert.AreEqual("featured", docs.Single(d => d.Value.StartsWith("The")).Parent?.Parent?.Attribute("name")?.Value);
        xml.Validate("<catalog><featured color='Red'/></catalog>", schema).ThrowIfFailed();
    }

    public class Conflict
    {
        [SchemaMember, SchemaRequired, SchemaNullable, XmlAttribute] public string? Name { get; set; }
    }

    [TestMethod]
    public void NullableAttributeConflictReturnsAMemberDiagnostic()
    {
        var model = SchemaQuill.Analyze<Conflict>().Value;
        var error = xml.GenerateSchema(model).Diagnostics.Single();
        Assert.AreEqual("Conflict.Name", error.Member);
        StringAssert.Contains(error.Message, "XmlAttribute");
        Assert.IsTrue(xml.Serialize(model, new Conflict()).Failed);
        Assert.IsTrue(xml.Deserialize(model, "<Conflict/>").Failed);
    }

    [TestMethod]
    public void SchemaViolationIdentifiesTheRepeatedItemsAttribute()
    {
        var schema = xml.GenerateSchema(SchemaQuill.Analyze<Catalog>().Value).Value;
        const string text = "<catalog><featured color='Red'/><items><item color='Red'/>\n<item color='Green'/></items></catalog>";
        var error = xml.Validate(text, schema, "input.xml").Diagnostics.Single();
        Assert.AreEqual("SQ2001", error.Code);
        Assert.AreEqual("input.xml", error.Location?.Source);
        Assert.AreEqual("/catalog/items/item[2]/@color", error.Location?.Path);
        Assert.AreEqual(2, error.Location?.Line);
        Assert.AreEqual(7, error.Location?.Column);
        StringAssert.Contains(error.Location?.Excerpt, "Green");
    }

    [TestMethod]
    public void UnsafeOrMalformedInputReturnsDiagnostics()
    {
        var model = SchemaQuill.Analyze<Selection>().Value;
        var schema = xml.GenerateSchema(model).Value;
        const string dtd = "<!DOCTYPE Selection [<!ENTITY x 'test'>]><Selection><label>&x;</label></Selection>";
        Assert.IsTrue(xml.Validate(dtd, schema).Failed);
        Assert.IsTrue(xml.Deserialize(model, dtd).Failed);
        Assert.IsTrue(xml.Validate("<Selection/>", "<!DOCTYPE schema>" + schema).Failed);
        Assert.IsTrue(xml.Validate("<Selection/>", "<schema/>").Failed);
        var malformed = xml.Validate("<Selection>\n</Other>", schema, "bad.xml").Diagnostics.Single();
        Assert.AreEqual("bad.xml", malformed.Location?.Source);
        Assert.AreEqual(2, malformed.Location?.Line);
        Assert.IsTrue(xml.Deserialize(model, "<Selection/>trailing").Failed);
        var deep = string.Concat(Enumerable.Repeat("<a>", 300)) + string.Concat(Enumerable.Repeat("</a>", 300));
        Assert.IsTrue(xml.Deserialize(model, deep).Failed);
    }

    [TestMethod]
    public void SourceMapTracksRepeatedItemsChoicesAndNil()
    {
        const string text = "<Folder label='root'><entries><leaf label='a'/>\n<leaf label='b'/></entries><picked-leaf label='c'/></Folder>";
        var model = SchemaQuill.Analyze<Folder>().Value;
        var folder = (Folder)xml.Deserialize(model, text).Value;
        ISourceLocator locator = xml;
        var map = locator.Locate(model, text, folder, "inventory.xml");
        Assert.AreEqual("/Folder", map.Find(folder).Single().Path);
        Assert.HasCount(2, map.Find(folder, nameof(folder.Entries)));
        Assert.AreEqual("/Folder/entries/leaf[2]", map.Find(folder.Entries[1]).Single().Path);
        var label = map.Find(folder.Entries[1], nameof(Entry.Label)).Single();
        Assert.AreEqual("/Folder/entries/leaf[2]/@label", label.Path);
        Assert.AreEqual(2, label.Line);
        Assert.AreEqual("inventory.xml", label.Source);
        Assert.AreEqual("/Folder/picked-leaf", map.Find(folder.Selected!).Single().Path);

        var nil = new Selection();
        var selection = SchemaQuill.Analyze<Selection>().Value;
        var nullable = locator.Locate(selection, xml.Serialize(selection, nil).Value, nil);
        Assert.HasCount(1, nullable.Find(nil, nameof(nil.Label)));
        Assert.IsEmpty(nullable.Find(nil, nameof(nil.Count)));
    }

    [TestMethod]
    public void ConversionErrorsReportTheOffendingValue()
    {
        var model = SchemaQuill.Analyze<Selection>().Value;
        const string input = "<Selection><label>x</label>\n<count>wrong</count></Selection>";
        var diagnostic = xml.Deserialize(model, input).Diagnostics.Single();
        Assert.AreEqual("/Selection/count", diagnostic.Location?.Path);
        Assert.AreEqual(2, diagnostic.Location?.Line);
        StringAssert.Contains(diagnostic.Location?.Excerpt, "wrong");
    }

    public class Options
    {
        [SchemaMember("id"), SchemaRequired] public Guid Id { get; set; }
        [SchemaMember("updated"), SchemaOptional] public DateTime Updated { get; set; }
        [SchemaMember("active"), SchemaOptional, XmlAttribute] public bool Active { get; set; }
    }

    [TestMethod]
    public void ElementDefaultAndNativeAttributeProduceAStandaloneSchema()
    {
        var model = SchemaQuill.Analyze<Options>(new() { UseXmlElements = true }).Value;
        var document = xml.Serialize(model, new Options { Id = Guid.NewGuid() }).Value;
        var root = XElement.Parse(document);
        Assert.IsNotNull(root.Element("id"));
        Assert.IsNotNull(root.Attribute("active"));
        var schema = xml.GenerateSchema(model).Value;
        xml.Validate(document, schema).ThrowIfFailed();
        root.Element("updated")!.Remove();
        xml.Validate(root.ToString(), schema).ThrowIfFailed();
        root.Element("id")!.Value = "not-a-guid";
        Assert.IsTrue(xml.Validate(root.ToString(), schema).Failed);
    }

    public class QueueData
    {
        [SchemaMember("names"), SchemaRequired] public List<string> Names { get; set; } = [];
    }

    [TestMethod]
    public void ListWrappersAllowEmptyButDisallowNilItems()
    {
        var model = SchemaQuill.Analyze<QueueData>().Value;
        var schema = xml.GenerateSchema(model).Value;
        const string input = "<QueueData xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance'><names><string xsi:nil='true'/></names></QueueData>";
        xml.Validate("<QueueData><names/></QueueData>", schema).ThrowIfFailed();
        Assert.IsTrue(xml.Validate("<QueueData/>", schema).Failed);
        Assert.IsTrue(xml.Validate(input, schema).Failed);
    }

    public class MandatorySelection
    {
        [SchemaMember, SchemaRequired, SchemaChoice("folder", typeof(Folder)), SchemaChoice("leaf", typeof(Leaf))]
        public Entry? Selected { get; set; }
    }

    [TestMethod]
    public void RequiredChoiceAcceptsExactlyOneAlternative()
    {
        var model = SchemaQuill.Analyze<MandatorySelection>().Value;
        var schema = xml.GenerateSchema(model).Value;
        const string leaf = "<leaf label='x'/>";
        const string folder = "<folder label='x'><entries/></folder>";
        bool Valid(string entries) => xml.Validate($"<MandatorySelection>{entries}</MandatorySelection>", schema).Success;
        Assert.IsTrue(Valid(leaf));
        Assert.IsTrue(Valid(folder));
        Assert.IsFalse(Valid(leaf + folder));
        Assert.IsFalse(Valid(""));
    }

    [TestMethod]
    public void SerializedXmlCanBeSavedAsUtf8()
    {
        var model = SchemaQuill.Analyze<QueueData>().Value;
        var text = xml.Serialize(model, new QueueData { Names = { "Søren" } }).Value;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
        Assert.AreEqual("Søren", XElement.Load(stream).Value);
    }

    [TestMethod]
    public void SchemaCannotResolveIncludesOrExceedTheInputLimit()
    {
        const string include = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:include schemaLocation="external.xsd"/>
              <xs:element name="root"/>
            </xs:schema>
            """;
        Assert.IsTrue(xml.Validate("<root/>", include).Failed);
        var oversized = new string(' ', 10 * 1024 * 1024);
        var model = SchemaQuill.Analyze<Selection>().Value;
        var schema = xml.GenerateSchema(model).Value;
        Assert.IsTrue(xml.Validate("<root/>", schema + oversized).Failed);
        Assert.IsTrue(xml.Validate("<Selection><label/></Selection>" + oversized, schema).Failed);
        Assert.IsTrue(xml.Deserialize(model, oversized + "<Selection/>").Failed);
    }

    [TestMethod]
    public void UndeclaredRootsAndNamespacesIdentifyTheExpectedRoot()
    {
        var schema = xml.GenerateSchema(SchemaQuill.Analyze<Catalog>().Value).Value;
        foreach (var input in new[] { "<wrong/>", "<catalog xmlns='urn:unknown'/>" })
        {
            var result = xml.Validate(input, schema);
            Assert.IsTrue(result.Failed);
            var issue = result.Diagnostics.Single();
            Assert.AreEqual("catalog", issue.Expected);
            Assert.AreEqual(XElement.Parse(input).Name.ToString(), issue.Actual);
            Assert.IsNotNull(issue.Suggestion);
        }
    }

    [TestMethod]
    public void MalformedSchemaDiagnosticLocatesTheSchemaInsteadOfTheDocument()
    {
        foreach (var schema in new[]
        {
            "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>\n</wrong>",
            "<xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema'>\n<xs:element name='a' type='missing'/></xs:schema>"
        })
        {
            var issue = xml.Validate("<a/>", schema, "input.xml").Diagnostics.Single();
            Assert.AreEqual("SQ2004", issue.Code);
            Assert.AreEqual(2, issue.Location?.Line);
            Assert.AreNotEqual("input.xml", issue.Location?.Source);
            Assert.IsNotNull(issue.Suggestion);
        }
    }

    [TestMethod]
    public void InvalidScalarValuesExposeTypesAndActualInput()
    {
        const string schema = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="root">
                <xs:complexType>
                  <xs:sequence><xs:element name="count" type="xs:int"/></xs:sequence>
                  <xs:attribute name="enabled" type="xs:boolean"/>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;
        var issues = xml.Validate("<root enabled='yes'><count>NaN</count></root>", schema).Diagnostics;
        Assert.HasCount(2, issues);
        Assert.AreEqual("xs:boolean", issues.Single(e => e.Actual == "yes").Expected);
        Assert.AreEqual("xs:int", issues.Single(e => e.Actual == "NaN").Expected);
        Assert.IsTrue(issues.All(e => !string.IsNullOrEmpty(e.Suggestion)));
    }

    public class NativeChoices
    {
        [SchemaMember, SchemaRequired, SchemaChoice("folder", typeof(Folder)), SchemaChoice("leaf", typeof(Leaf))]
        [XmlElement("selected-leaf", typeof(Leaf)), XmlElement("selected-folder", typeof(Folder))]
        public Entry? Selected { get; set; }

        [SchemaMember, SchemaRequired, SchemaChoice("folder", typeof(Folder)), SchemaChoice("leaf", typeof(Leaf))]
        [XmlArray("all"), XmlArrayItem("child-leaf", typeof(Leaf)), XmlArrayItem("child-folder", typeof(Folder))]
        public List<Entry> Entries { get; } = [];
    }

    [TestMethod]
    public void ChoiceNamesFollowTheDeclaredTypesThroughNativeOverrides()
    {
        var model = SchemaQuill.Analyze<NativeChoices>().Value;
        string[] Names(string member) => xml.ChoiceNames(model, model.Types[model.Root].Members.Single(m => m.Name == member)).ToArray();
        CollectionAssert.AreEqual(new[] { "selected-folder", "selected-leaf" }, Names(nameof(NativeChoices.Selected)));
        CollectionAssert.AreEqual(new[] { "child-folder", "child-leaf" }, Names(nameof(NativeChoices.Entries)));
        var sample = new NativeChoices { Selected = new Folder(), Entries = { new Leaf() } };
        var root = XElement.Parse(xml.Serialize(model, sample).Value);
        Assert.IsNotNull(root.Element("selected-folder"));
        Assert.IsNotNull(root.Element("all")?.Element("child-leaf"));
        xml.Validate(root.ToString(), xml.GenerateSchema(model).Value).ThrowIfFailed();
        var folder = SchemaQuill.Analyze<Folder>().Value;
        foreach (var member in folder.Types[folder.Root].Members)
            CollectionAssert.AreEqual(member.Choices.Select(c => c.Name).ToArray(), xml.ChoiceNames(folder, member).ToArray());
    }

    public class PrepopulatedQueue
    {
        [SchemaMember("items"), SchemaRequired, XmlArrayItem("item")]
        public List<Item> Items { get; } = [new Item()];
    }

    [TestMethod]
    public void MismatchedCollectionCountsLeaveItemBindingsUnassigned()
    {
        var model = SchemaQuill.Analyze<PrepopulatedQueue>().Value;
        const string text = "<PrepopulatedQueue><items><item color='azure'/></items></PrepopulatedQueue>";
        var queue = (PrepopulatedQueue)xml.Deserialize(model, text).Value;
        Assert.HasCount(2, queue.Items);
        var map = xml.Locate(model, text, queue);
        Assert.HasCount(1, map.Find(queue, nameof(queue.Items)));
        foreach (var item in queue.Items)
        {
            Assert.IsEmpty(map.Find(item));
            Assert.IsEmpty(map.Find(item, nameof(item.Color)));
        }
    }

    public class MixedChoices
    {
        [SchemaMember, SchemaRequired, SchemaChoice("folder", typeof(Folder)), SchemaChoice("leaf", typeof(Leaf))]
        [XmlElement("native-folder", typeof(Folder))]
        public Entry? Selected { get; set; }

        [SchemaMember, SchemaRequired, SchemaChoice("folder", typeof(Folder)), SchemaChoice("leaf", typeof(Leaf))]
        [XmlArrayItem("native-leaf", typeof(Leaf))]
        public List<Entry> Entries { get; } = [];
    }

    [TestMethod]
    public void NativeChoiceNamesOverrideOnlyTheCorrespondingType()
    {
        var model = SchemaQuill.Analyze<MixedChoices>().Value;
        var members = model.Types[model.Root].Members;
        CollectionAssert.AreEqual(new[] { "native-folder", "leaf" }, xml.ChoiceNames(model, members.Single(m => m.Name == "Selected")).ToArray());
        CollectionAssert.AreEqual(new[] { "folder", "native-leaf" }, xml.ChoiceNames(model, members.Single(m => m.Name == "Entries")).ToArray());
        var sample = new MixedChoices { Selected = new Leaf(), Entries = { new Folder() } };
        var root = XElement.Parse(xml.Serialize(model, sample).Value);
        Assert.IsNotNull(root.Element("leaf"));
        Assert.IsNotNull(root.Element("Entries")?.Element("folder"));
        xml.Validate(root.ToString(), xml.GenerateSchema(model).Value).ThrowIfFailed();
    }
}
