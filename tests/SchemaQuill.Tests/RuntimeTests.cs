namespace SchemaQuill.Tests;

[TestClass]
public class RuntimeTests
{
    public class Wrapped
    {
        [SchemaMember("items"), SchemaRequired, SchemaNullable] public List<string>? Items { get; set; } = [];
    }

    [TestMethod]
    public void ExplicitNilOnAWritableListSurvivesAReadEvenWithAnInitializer()
    {
        var xml = new XmlFormat();
        var text = xml.Write(new Wrapped { Items = null }).Value;
        var read = xml.Read<Wrapped>(text, trackSource: true);
        Assert.IsNull(read.Value.Items);
        StringAssert.Contains(read.Sources!.Find(read.Value, nameof(Wrapped.Items)).Single().RawExcerpt, "nil");
        Assert.IsEmpty(xml.Read<Wrapped>("<Wrapped><items/></Wrapped>").Value.Items!);
    }

    [TestMethod]
    public void InputLimitsArePerProviderAndApplyToSchemaAndDocument()
    {
        foreach (var format in new IDataFormat[] { new XmlFormat(maxCharactersInDocument: 512), new JsonFormat(maxCharactersInDocument: 512) })
        {
            var schema = format.GenerateSchema(Quill.Analyze<Probe>().Value).Value;
            var text = format.Write(new Probe { Code = "A" }).Value;
            format.Validate(text, schema).ThrowIfFailed();
            Assert.IsTrue(format.Validate(text, schema.PadRight(513)).Failed);
            Probe.Count = 0;
            Assert.IsTrue(format.Read<Probe>(text.PadRight(513), schema).Failed);
            Assert.AreEqual(0, Probe.Count);
            Assert.IsTrue(format.Deserialize(Quill.Analyze<Probe>().Value, text.PadRight(513)).Failed);
        }
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new XmlFormat(0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new JsonFormat(-1));
    }

    [TestMethod]
    public void StrictWarningsStopDeserializationBeforeConstruction()
    {
        Probe.Count = 0;
        var result = new LineFormat().Read<Probe>("test", warningsAsErrors: true);
        Assert.IsTrue(result.Failed);
        Assert.AreEqual(0, Probe.Count);
        Assert.IsTrue(result.Diagnostics.Any(d => d.Code == "LINE01" && d.Severity == Severity.Error));
    }

    [TestMethod]
    public void MissingNestedXmlAttributeIdentifiesTheRequiredMember()
    {
        var result = new XmlFormat().Read<Envelope>("<Envelope><catalog><rows/></catalog></Envelope>");
        Assert.AreEqual("Catalog.Price", result.Diagnostics.Single().Member);
    }

    [TestMethod]
    public void MissingNestedPropertyIdentifiesTheRequiredMember()
    {
        var result = new JsonFormat().Read<Envelope>("""{"catalog":{"rows":[]}}""");
        Assert.AreEqual("Catalog.Price", result.Diagnostics.Single().Member);
    }

    public class Envelope
    {
        [SchemaMember("catalog"), SchemaRequired] public Catalog Catalog { get; set; } = new();
    }

    public class Catalog
    {
        [SchemaMember("price"), SchemaRequired] public int Price { get; set; }
        [SchemaMember("rows"), SchemaRequired, System.Xml.Serialization.XmlArrayItem("row")]
        public List<Row> Rows { get; set; } = [];
    }

    public class Row
    {
        [SchemaMember("price"), SchemaOptional] public int Price { get; set; }
    }

    [TestMethod]
    public void RepeatedWireNamesResolveWithinTheCorrectCollectionItem()
    {
        var xml = new XmlFormat().Read<Catalog>("<Catalog price='1'><rows><row price='x'/></rows></Catalog>");
        var json = new JsonFormat().Read<Catalog>("""{"price":1,"rows":[{"price":"x"}]}""");
        foreach (var result in new[] { xml, json })
            Assert.AreEqual("Row.Price", result.Diagnostics.First().Member);
    }

    public sealed class Counts
    {
        [SchemaMember("count"), SchemaRequired, SchemaNullable] public int? Count { get; set; }
        [SchemaMember("limit"), SchemaOptional, SchemaNullable] public int? Limit { get; set; }
    }

    [TestMethod]
    public void OriginalPresenceIsDiagnosticOnlyWhenWritingCurrentNullableValues()
    {
        foreach (var format in new IDataFormat[] { new XmlFormat(), new JsonFormat() })
        {
            var xml = format.Id == "xml";
            Assert.IsTrue(format.Read<Counts>(xml ? "<Counts/>" : "{}").Failed);
            var input = xml ? "<Counts><count>0</count></Counts>" : """{"count":0}""";
            var read = format.Read<Counts>(input, trackSource: true);
            Assert.AreEqual(0, read.Value.Count);
            Assert.IsEmpty(read.Sources!.Find(read.Value, nameof(Counts.Limit)));

            var text = format.Write(read.Value).Value;
            var written = format.Read<Counts>(text, trackSource: true);
            Assert.AreEqual(0, written.Value.Count);
            Assert.IsNull(written.Value.Limit);
            Assert.HasCount(1, written.Sources!.Find(written.Value, nameof(Counts.Limit)));

            read.Value.Count = null;
            read.Value.Limit = 7;
            var edited = format.Read<Counts>(format.Write(read.Value).Value, trackSource: true);
            Assert.IsNull(edited.Value.Count);
            Assert.HasCount(1, edited.Sources!.Find(edited.Value, nameof(Counts.Count)));
            Assert.AreEqual(7, edited.Value.Limit);
            Assert.IsEmpty(read.Sources.Find(read.Value, nameof(Counts.Limit)));
        }
    }

    public sealed class Device
    {
        [SchemaMember("id"), SchemaRequired] public Guid Identifier { get; set; }
    }

    [TestMethod]
    public void ConversionAfterSuccessfulValidationRetainsDocumentAndMember()
    {
        var result = new JsonFormat().Read<Device>("""{"id":"invalid"}""", source: "device.json");
        var issue = result.Diagnostics.Single();
        Assert.AreEqual("device.json", issue.Location?.Source);
        Assert.AreEqual("Device.Identifier", issue.Member);
    }

    [TestMethod]
    public void TypedWriteRejectsMissingRequiredXmlAttribute()
    {
        var result = new XmlFormat().Write(new Probe { Code = null! });
        Assert.IsTrue(result.Failed);
        StringAssert.Contains(result.Diagnostics.First().Message, "code");
    }

    public sealed class LineFormat : IDataFormat, ISourceLocator
    {
        public string Id => "line";
        public string Map(SchemaModel model, SchemaMemberInfo member) => member.Name;
        public Result<string> GenerateSchema(SchemaModel model,
            IReadOnlyDictionary<System.Reflection.MemberInfo, string>? summaries = null) =>
            Result<string>.Ok("one nonempty line", [new("LINE00", "Example schema.", Severity.Warning)]);

        public Result<string> Serialize(SchemaModel model, object value) => Result<string>.Ok(((Probe)value).Code);

        public Result<bool> Validate(string document, string schema, string? source = null) =>
            document.Length > 0 && !document.Contains('\n')
                ? Result<bool>.Ok(true, [new("LINE01", "Sample format.", Severity.Warning)])
                : Result<bool>.Fail(new Diagnostic("LINE02", "Expected one line."));

        public Result<object> Deserialize(SchemaModel model, string document) =>
            Result<object>.Ok(new Probe { Code = document });

        public SourceMap Locate(SchemaModel model, string document, object value, string? source = null)
        {
            var map = new SourceMap();
            map.Add(value, nameof(Probe.Code), new("code", 1, 1, document, source));
            return map;
        }
    }

    [TestMethod]
    public void AThirdPartyFormatCanSupplySourceLocationsWithoutLosingWarnings()
    {
        var result = new LineFormat().Read<Probe>("test", source: "input.txt", trackSource: true);
        Assert.AreEqual("input.txt", result.Sources!.Find(result.Value, "Code").Single().Source);
        CollectionAssert.AreEqual(new[] { "LINE00", "LINE01" }, result.Diagnostics.Select(d => d.Code).ToArray());
        Assert.IsTrue(result.Diagnostics.All(d => d.Severity == Severity.Warning));
        Assert.IsNull(new LineFormat().Read<Probe>("test").Sources);
    }

    [TestMethod]
    public void ReadAndWriteUseTheSameMappedContract()
    {
        foreach (var format in new IDataFormat[] { new XmlFormat(), new JsonFormat() })
        {
            var text = format.Write(new RoundTripTests.Person { Name = "Ana" }).Value;
            var result = format.Read<RoundTripTests.Person>(text);
            Assert.AreEqual("Ana", result.Value.Name);
        }
    }

    [SchemaRoot("probe")]
    public sealed class Probe
    {
        public static int Count { get; set; }
        public Probe() => Count++;
        [SchemaMember("code"), SchemaRequired] public string Code { get; set; } = "";
    }

    [TestMethod]
    public void SchemaFailurePreventsObjectConstructionInBothFormats()
    {
        Probe.Count = 0;
        Assert.IsTrue(new JsonFormat().Read<Probe>("{}").Failed);
        Assert.IsTrue(new XmlFormat().Read<Probe>("<probe/>").Failed);
        Assert.AreEqual(0, Probe.Count);
    }
}
