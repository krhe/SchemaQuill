using System.Text;
using System.Text.Json;
using System.Xml.Serialization;

namespace SchemaQuill.Tests;

[TestClass]
public class SourceAttributionTests
{
    public class ReverseList : List<Item>
    {
        public new void Add(Item item) => Insert(0, item);
    }

    public class Reordered
    {
        [SchemaMember("items"), SchemaRequired, XmlArrayItem("item")]
        public ReverseList Items { get; } = [];
    }

    [TestMethod]
    public void ReorderedCustomCollectionsDoNotMisattributeOriginalValues()
    {
        var xml = new XmlFormat();
        var result = xml.Read<Reordered>("<Reordered><items><item text='a'/><item text='b'/></items></Reordered>", trackSource: true);
        var instance = result.Value;
        var first = instance.Items[0];
        Assert.AreEqual("b", first.Text);
        var jsonMap = new JsonFormat().Locate(Quill.Analyze<Reordered>().Value,
            """{"items":[{"text":"a"},{"text":"b"}]}""", instance);
        foreach (var map in new[] { result.Sources!, jsonMap })
        {
            Assert.AreEqual(SourceCorrelationStatus.CorrelationUnavailable, map.GetCorrelationStatus(first));
            Assert.IsEmpty(map.Find(first, nameof(Item.Text)));
            Assert.HasCount(2, map.Find(instance, nameof(Reordered.Items)));
        }
    }

    public class Item
    {
        [SchemaMember("text"), SchemaRequired]
        public string Text { get; set; } = "";
    }

    [TestMethod]
    public void XmlRangesIncludeMarkupQuotesAndOriginalLineBreaks()
    {
        const string attribute = "text =\r\n    'A &amp; B'";
        const string element = "<Item\r\n  " + attribute + "></Item>";
        var result = new XmlFormat().Read<Item>("  " + element + "\r\n", trackSource: true);
        result.ThrowIfFailed();
        var root = result.Sources!.Find(result.Value).Single();
        Assert.AreEqual(SourceNodeKind.XmlElement, root.NodeKind);
        Assert.AreEqual(4, root.Column);
        Assert.AreEqual(1, root.StartLine);
        Assert.AreEqual(3, root.StartColumn);
        Assert.AreEqual(3, root.EndLine);
        Assert.AreEqual(24, root.EndColumn);
        Assert.AreEqual(element, root.RawExcerpt);

        var text = result.Sources.Find(result.Value, nameof(Item.Text)).Single();
        Assert.AreEqual(SourceNodeKind.XmlAttribute, text.NodeKind);
        Assert.AreEqual(2, text.StartLine);
        Assert.AreEqual(3, text.StartColumn);
        Assert.AreEqual(3, text.EndLine);
        Assert.AreEqual(16, text.EndColumn);
        Assert.AreEqual(attribute, text.RawExcerpt);
    }

    [TestMethod]
    public void NormalizedXmlFormatsAttributesAndChildrenWithoutChangingTheRawSource()
    {
        const string input = "<Basket><items>\r\n <item text='a > b'/></items></Basket>";
        var result = new XmlFormat().Read<Basket>(input, trackSource: true);
        result.ThrowIfFailed();
        var map = result.Sources!;
        var item = result.Value.Items.Single();
        Assert.AreEqual("<item text='a > b'/>", map.Find(item).Single().RawExcerpt);
        Assert.AreEqual("text=\"a &gt; b\"", map.Find(item, nameof(Item.Text)).Single().NormalizedExcerpt);
        var root = map.Find(result.Value).Single();
        Assert.AreEqual(input, root.RawExcerpt);
        Assert.AreEqual("""
            <Basket>
                <items>
                    <item
                        text="a &gt; b" />
                </items>
            </Basket>
            """.ReplaceLineEndings("\n"), root.NormalizedExcerpt);
    }

    [TestMethod]
    public void JsonRangesTrackOriginalEscapesAndUtf16ColumnsAcrossContainers()
    {
        const string value = "\"🚀\\u00e6\"";
        const string item = "{\"text\": " + value + "}";
        const string items = "[\r\n   " + item + "\r\n ]";
        const string input = "{\"items\": " + items + "}";
        var result = new JsonFormat().Read<Basket>(input, trackSource: true);
        result.ThrowIfFailed();
        var map = result.Sources!;
        var list = result.Value.Items;
        var array = map.Find(list).Single();
        Assert.AreEqual(SourceNodeKind.JsonArray, array.NodeKind);
        Assert.AreEqual(1, array.StartLine);
        Assert.AreEqual(11, array.StartColumn);
        Assert.AreEqual(3, array.EndLine);
        Assert.AreEqual(3, array.EndColumn);
        Assert.AreEqual(items, array.RawExcerpt);
        var child = map.Find(list.Single()).Single();
        Assert.AreEqual(SourceNodeKind.JsonObject, child.NodeKind);
        Assert.AreEqual(item, child.RawExcerpt);
        var text = map.Find(list.Single(), nameof(Item.Text)).Single();
        Assert.AreEqual(SourceNodeKind.JsonValue, text.NodeKind);
        Assert.AreEqual(2, text.StartLine);
        Assert.AreEqual(13, text.StartColumn);
        Assert.AreEqual(2, text.EndLine);
        Assert.AreEqual(23, text.EndColumn);
        Assert.AreEqual(value, text.RawExcerpt);
        Assert.AreEqual(JsonSerializer.Serialize(result.Value.Items[0].Text),
            text.NormalizedExcerpt);
        StringAssert.StartsWith(array.NormalizedExcerpt, "[\n    {\n        \"text\": ");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ExcerptsKeepBothEndsOfLongValuesWithoutSplittingUnicode(bool xml)
    {
        string payload = string.Concat(Enumerable.Repeat("🚀á", 5000));
        string input = xml ? $"<Item text='{payload}'/>" : $"{{\"text\":\"{payload}\"}}";
        IDataFormat format = xml ? new XmlFormat() : new JsonFormat();
        var result = format.Read<Item>(input, trackSource: true);
        result.ThrowIfFailed();
        var span = result.Sources!.Find(result.Value).Single();
        Assert.IsTrue(span.IsTruncated);
        Assert.AreEqual(input.Length + 1, span.EndColumn);
        StringAssert.StartsWith(span.RawExcerpt, input[..30]);
        StringAssert.EndsWith(span.RawExcerpt, input[^30..]);
        foreach (var excerpt in new[] { span.RawExcerpt, span.NormalizedExcerpt })
        {
            Assert.IsNotNull(excerpt);
            StringAssert.Contains(excerpt, "source omitted");
            Assert.IsLessThanOrEqualTo(16 * 1024, new UTF8Encoding(false, true).GetByteCount(excerpt));
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void LineContextNeverEndsOnHalfOfASurrogatePair(bool xml)
    {
        string prefix = xml ? "<Item text='" : "{\"text\":\"";
        int width = xml ? 200 : 160;
        string input = prefix.PadRight(width - 1, 'a') + "🚀" + (xml ? "'/>" : "\"}");
        IDataFormat format = xml ? new XmlFormat() : new JsonFormat();
        var result = format.Read<Item>(input, trackSource: true);
        result.ThrowIfFailed();
        var span = result.Sources!.Find(result.Value).Single();
        Assert.AreEqual(input[..(width - 1)], span.Excerpt);
        Assert.IsFalse(span.IsTruncated);
    }

    [TestMethod]
    public void IsTruncatedReportsOmittedBytesEvenIfTheExcerptHasTheOriginalCharacterCount()
    {
        const string marker = "\n... source omitted ...\n";
        string text = "text=\"".PadRight(8180, 'a') + new string('æ', marker.Length) + "\"".PadLeft(8180, 'b');
        var result = new XmlFormat().Read<Item>($"<Item {text}/>", trackSource: true);
        result.ThrowIfFailed();
        var span = result.Sources!.Find(result.Value, nameof(Item.Text)).Single();
        StringAssert.Contains(span.RawExcerpt, marker);
        Assert.IsTrue(span.IsTruncated);
    }

    [TestMethod]
    public void SchemaDefaultsDoNotChangeTheOriginalRangeOfAnInvalidElement()
    {
        const string schema = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="item">
                <xs:complexType>
                  <xs:attribute name="id" type="xs:string" use="required"/>
                  <xs:attribute name="size" type="xs:int" default="1"/>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;
        const string input = "<item/>";
        var result = new XmlFormat().Validate(input, schema);
        var span = result.Diagnostics.Single().Location!;
        Assert.AreEqual(input, span.RawExcerpt);
        Assert.AreEqual("<item />", span.NormalizedExcerpt);
    }

    public class ReusingList : List<Item>
    {
        public new void Add(Item item) => base.Add(Count == 0 ? item : this[0]);
    }

    public class Basket
    {
        [SchemaMember("items"), SchemaRequired, XmlArrayItem("item")]
        public ReusingList Items { get; } = [];
    }

    [TestMethod]
    [DataRow("<Basket><items><item text='a'/><item text='b'/></items></Basket>")]
    [DataRow("""{"items":[{"text":"a"},{"text":"b"}]}""")]
    public void ReusedReferencesLoseObjectAndMemberSpansButKeepOwnerOccurrences(string document)
    {
        var model = SchemaQuill.Analyze<Basket>().Value;
        var xml = new XmlFormat();
        const string input = "<Basket><items><item text='a'/><item text='b'/></items></Basket>";
        var basket = (Basket)xml.Deserialize(model, input).Value;
        var item = basket.Items[0];
        Assert.AreSame(item, basket.Items[1]);

        ISourceLocator format = document.StartsWith('<') ? xml : new JsonFormat();
        var map = format.Locate(model, document, basket);
        Assert.HasCount(2, map.Find(basket, nameof(Basket.Items)));
        Assert.IsEmpty(map.Find(item));
        Assert.IsEmpty(map.Find(item, nameof(Item.Text)));
        Assert.AreEqual(SourceCorrelationStatus.CorrelationUnavailable, map.GetCorrelationStatus(item));
        Assert.AreEqual(SourceCorrelationStatus.Correlated, map.GetCorrelationStatus(basket));
        Assert.AreEqual(SourceCorrelationStatus.NotTracked, map.GetCorrelationStatus(new Item()));
    }
}
