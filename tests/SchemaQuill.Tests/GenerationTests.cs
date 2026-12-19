namespace SchemaQuill.Tests;

[TestClass]
public class GenerationTests
{
    [TestMethod]
    public void DraftCoverageReportShowsOnlyMissingMembersForEachView()
    {
        var result = Quill.For<Subset>().WithCoverageReport().RequireCompleteDocumentation(false)
            .GenerateMarkdown("xml", ReferenceView.Xml).GenerateHtml("json", ReferenceView.Json)
            .GenerateHugo("hugo").GenerateLatex("tex").Run();
        result.ThrowIfFailed();
        foreach (var name in new[] { "xml", "hugo", "tex" })
        {
            StringAssert.Contains(result.Artifacts[name], "1 of 4");
            StringAssert.Contains(result.Artifacts[name], "Unpublished.Value");
            Assert.DoesNotContain("Subset.Cache", result.Artifacts[name]);
        }
        StringAssert.Contains(result.Artifacts["json"], "1 of 1");
        Assert.DoesNotContain("Unpublished", result.Artifacts["json"]);
    }

    [Documentation("Text.\n\n```html\n<!-- DETAILED -->\n```\n\nMore text.")]
    public class Delimiter;

    [TestMethod]
    public void LiteralDelimiterInsideCodeRemainsPartOfTheExample()
    {
        var doc = DocumentationCatalog.Resolve(Quill.Analyze<Delimiter>().Value);
        Assert.AreEqual("Text.", doc.Summaries[typeof(Delimiter)]);
        StringAssert.Contains(doc.Bodies[typeof(Delimiter)], "<!-- DETAILED -->");
    }

    [Documentation("Text.\n\n```line\nwire-record\n```\n\n```csharp\nvar keep = 1;\n```")]
    public class Fragments;

    [TestMethod]
    public void RegisteredLanguageFencesFollowTheViewAndUnrelatedLanguagesRemain()
    {
        var result = Quill.For<Fragments>().AddDataFormat(new RuntimeTests.LineFormat())
            .GenerateMarkdown("json", ReferenceView.Json)
            .GenerateDocumentation("line", new MarkdownRenderer(), "line").Run();
        result.ThrowIfFailed();
        Assert.DoesNotContain("wire-record", result.Artifacts["json"]);
        StringAssert.Contains(result.Artifacts["line"], "wire-record");
        StringAssert.Contains(result.Artifacts["json"], "var keep");
    }

    [Documentation("A document.")]
    public class Conditional
    {
        [SchemaMember, SchemaRequired, Documentation("<!-- format:xml -->\nOnly XML instructions.\n<!-- /format -->")]
        public int Value { get; set; }
    }

    [TestMethod]
    public void FilteredOutProseCannotSatisfyJsonCoverage()
    {
        Quill.For<Conditional>().GenerateXsd("xsd").Run().ThrowIfFailed();
        var result = Quill.For<Conditional>().GenerateXsd("xsd").GenerateJsonSchema("json").Run();
        Assert.IsTrue(result.Failed);
        Assert.AreEqual(50d, result.Coverage!.Percentage);
        Assert.AreEqual("Conditional.Value", result.Diagnostics.Single().Member);
        var draft = Quill.For<Conditional>().GenerateMarkdown("ref", ReferenceView.Json)
            .RequireCompleteDocumentation(false).Run();
        draft.ThrowIfFailed();
        Assert.AreEqual(Severity.Warning, draft.Diagnostics.Single().Severity);
    }

    public class NeedsConstructor(int value)
    {
        [SchemaMember, SchemaRequired] public int Value { get; set; } = value;
    }
    public class Misconfigured
    {
        [SchemaMember, SchemaRequired] public List<NeedsConstructor> Items { get; set; } = [];
    }

    [TestMethod]
    public void UnsupportedXmlContractsDoNotCrashDependentRenderers()
    {
        var result = Quill.For<Misconfigured>().RequireCompleteDocumentation(false)
            .GenerateMarkdown("xml", ReferenceView.Xml).GenerateMarkdown("json", ReferenceView.Json).Run();
        Assert.IsTrue(result.Failed);
        Assert.IsFalse(result.Artifacts.ContainsKey("xml"));
        Assert.IsTrue(result.Artifacts.ContainsKey("json"));
    }

    [SchemaRoot("delivery-list"), Documentation("Dispatch options & terms.")]
    public class Dispatch
    {
        [SchemaMember("service"), SchemaRequired, SchemaChoice("air", typeof(Air)), SchemaChoice("sea", typeof(Sea))]
        [System.Xml.Serialization.XmlElement("flight", typeof(Air))]
        [System.Text.Json.Serialization.JsonPropertyName("channel")]
        [Documentation("Choose a carrier.\n\n<!-- format:xml -->\nFlight guide.\n<!-- /format -->\n\n<!-- format:json -->\nChannel guide.\n<!-- /format -->")]
        public Transport Service { get; set; } = new Air();
    }

    public abstract class Transport
    {
        [SchemaMember("label"), SchemaRequired, Documentation("Carrier name.")]
        public string Label { get; set; } = "København";
    }

    [Documentation("By air.")] public class Air : Transport;
    [Documentation("By sea.")] public class Sea : Transport;

    [TestMethod]
    public void EveryRendererRespectsPolymorphicWireNamesLinksAndProseAcrossViews()
    {
        var job = Quill.For<Dispatch>().WithExample("Departure", new Dispatch());
        foreach (var view in Enum.GetValues<ReferenceView>())
            job.GenerateHtml($"{view}.html", view).GenerateMarkdown($"{view}.md", view)
                .GenerateHugo($"{view}.hugo", view).GenerateLatex($"{view}.tex", view);
        var result = job.Run();
        result.ThrowIfFailed();
        Assert.HasCount(16, result.Artifacts);
        foreach (var (name, text) in result.Artifacts)
        {
            bool xml = name.StartsWith("Combined") || name.StartsWith("Xml");
            bool json = name.StartsWith("Combined") || name.StartsWith("Json");
            foreach (var term in new[] { "flight", "Flight guide.", "delivery-list" })
                Assert.AreEqual(xml, text.Contains(term), $"{name} {term}");
            foreach (var term in new[] { "channel", "Channel guide." })
                Assert.AreEqual(json, text.Contains(term), $"{name} {term}");
            Assert.AreEqual(xml || json, text.Contains("Departure"), name);
            foreach (var term in new[] { "By air.", "By sea.", "required", "service" })
                StringAssert.Contains(text, term, name);
            foreach (var target in new[] { "air", "sea" })
                StringAssert.Contains(text, name.EndsWith(".tex") ? $"\\hyperlink{{{target}}}" : $"#{target}", name);
            if (name.EndsWith(".html")) StringAssert.Contains(text, "&amp;");
            if (name.EndsWith(".html")) Assert.DoesNotContain(@"\|", text);
            if (name.EndsWith(".tex")) StringAssert.Contains(text, "\\&");
        }
    }

    [System.Xml.Serialization.XmlRoot("shipping-catalog"), SchemaRoot("common")]
    [Documentation("Items ready to ship.")]
    public class Shipment
    {
        [SchemaMember("items"), SchemaRequired, Documentation("Names of items.")]
        [System.Xml.Serialization.XmlArrayItem("entry")]
        public List<string> Items { get; set; } = [];
    }

    [TestMethod]
    public void ReferenceShowsTheEffectiveRootWrapperAndItemWithoutAnExample()
    {
        var result = Quill.For<Shipment>().GenerateMarkdown("xml", ReferenceView.Xml)
            .GenerateLatex("tex", ReferenceView.Xml)
            .GenerateHtml("json", ReferenceView.Json).GenerateHugo("model", ReferenceView.Model).Run();
        result.ThrowIfFailed();
        StringAssert.Contains(result.Artifacts["xml"], "shipping-catalog");
        StringAssert.Contains(result.Artifacts["tex"], "shipping-catalog");
        StringAssert.Contains(result.Artifacts["xml"], "items / entry");
        foreach (var name in new[] { "json", "model" })
            Assert.DoesNotContain("shipping-catalog", result.Artifacts[name]);
    }

    [Documentation("Line record.\n\n<!-- format:line -->\nOne line per record.\n<!-- /format -->\n\n<!-- format:xml -->\nXML only.\n<!-- /format -->")]
    public class Plain
    {
        [SchemaMember("code"), SchemaRequired, Documentation("Record code.")] public string Code { get; set; } = "";
    }

    [TestMethod]
    public void RegisteredFormatCanHaveItsOwnReferenceAndProse()
    {
        var job = SchemaQuill.For<Plain>().AddDataFormat(new RuntimeTests.LineFormat())
            .GenerateDocumentation("line.md", new MarkdownRenderer(), formatId: "line")
            .GenerateDocumentation("names", new NamesRenderer(), formatId: "line")
            .GenerateMarkdown("xml.md", ReferenceView.Xml).Run();
        job.ThrowIfFailed();
        Assert.AreEqual("line=code", job.Artifacts["names"]);
        StringAssert.Contains(job.Artifacts["line.md"], "One line per record.");
        Assert.DoesNotContain("XML only.", job.Artifacts["line.md"]);
        Assert.DoesNotContain("One line per record.", job.Artifacts["xml.md"]);
        Assert.IsTrue(SchemaQuill.For<Plain>().GenerateDocumentation("bad", new HtmlRenderer(), "missing").Run().Failed);
    }

    [Documentation("A record.")]
    public class Subset
    {
        [SchemaMember, SchemaRequired, System.Text.Json.Serialization.JsonIgnore]
        public Unpublished Extra { get; set; } = new();

        [SchemaMember, SchemaRequired, System.Text.Json.Serialization.JsonIgnore, System.Xml.Serialization.XmlIgnore]
        public int Cache { get; set; }
    }

    public class Unpublished
    {
        [SchemaMember, SchemaRequired] public string Value { get; set; } = "";
    }

    [TestMethod]
    public void CoverageCountsOnlyReachableMembersOfTheRequestedOutputs()
    {
        var json = SchemaQuill.For<Subset>().GenerateJsonSchema("json").GenerateHtml("ref", ReferenceView.Json).Run();
        json.ThrowIfFailed();
        Assert.AreEqual(1, json.Coverage!.Total);
        var both = SchemaQuill.For<Subset>().GenerateMarkdown("ref").Run();
        Assert.AreEqual(4, both.Coverage!.Total);
        Assert.HasCount(3, both.Coverage.Missing);
        var independent = SchemaQuill.For<Subset>().GenerateMarkdown("model", ReferenceView.Model).Run();
        Assert.AreEqual(5, independent.Coverage!.Total);
    }

    [Documentation("A product.")]
    public class Product
    {
        [SchemaMember("code"), SchemaRequired]
        [Documentation("<!-- format:xml -->\nAttribute guide.\n<!-- /format -->\n\nCommon guide.")]
        public string Code { get; set; } = "";
    }

    [TestMethod]
    public void SummaryIsExtractedFromTheSelectedFormatsProse()
    {
        var result = SchemaQuill.For<Product>().GenerateXsd("xsd").GenerateJsonSchema("json")
            .GenerateMarkdown("ref", ReferenceView.Json).GenerateMarkdown("model", ReferenceView.Model).Run();
        result.ThrowIfFailed();
        StringAssert.Contains(result.Artifacts["xsd"], "Attribute guide.");
        foreach (var name in new[] { "json", "ref", "model" })
        {
            Assert.DoesNotContain("Attribute guide.", result.Artifacts[name]);
            StringAssert.Contains(result.Artifacts[name], "Common guide.");
        }
    }

    [TestMethod]
    public void TheDocumentTitleLeavesTheRootTypeAnchorAvailable()
    {
        var result = SchemaQuill.For<Person>().GenerateMarkdown("ref.md").Run();
        StringAssert.StartsWith(result.Artifacts["ref.md"], "# Person reference\n\n## Person\n");
    }

    [TestMethod]
    public void DocumentationAloneChecksOnlyTheRequestedWireMappings()
    {
        GenerationResult Reference(ReferenceView view) => SchemaQuill.For<XmlFormatTests.Conflict>()
            .RequireCompleteDocumentation(false).GenerateMarkdown("ref.md", view).Run();

        Reference(ReferenceView.Json).ThrowIfFailed();
        Reference(ReferenceView.Model).ThrowIfFailed();
        foreach (var view in new[] { ReferenceView.Xml, ReferenceView.Combined })
        {
            var result = Reference(view);
            Assert.IsTrue(result.Failed);
            Assert.IsTrue(result.Diagnostics.Any(d => d.Member == "Conflict.Name" && d.Message.Contains("XmlAttribute")));
        }
    }

    [TestMethod]
    public void XmlExamplesOmitUnusedSchemaNamespaces()
    {
        var result = SchemaQuill.For<Person>()
            .WithExample("Name", new Person { Name = "Ana" })
            .GenerateMarkdown("ref.md", ReferenceView.Xml)
            .Run();
        StringAssert.Contains(result.Artifacts["ref.md"], "<person name=\"Ana\" />");
    }

    [TestMethod]
    public void ExecutableJsonExamplesUseIndentedReadableText()
    {
        var result = SchemaQuill.For<Person>()
            .WithExample("Name", new Person { Name = "Sørensen" })
            .GenerateMarkdown("ref.md", ReferenceView.Json)
            .Run();
        StringAssert.Contains(result.Artifacts["ref.md"], "{\n  \"name\": \"Sørensen\"\n}");
    }

    [TestMethod]
    public void ConcurrentConventionsKeepSerializerAndDocumentationMappingsAligned()
    {
        Parallel.For(0, 10, i =>
        {
            bool elements = i % 2 == 0;
            var options = new SchemaOptions { UseXmlElements = elements };
            var model = SchemaQuill.Analyze<Person>(options).Value;
            var format = new XmlFormat();
            var value = new Person { Name = "Ana" };
            var text = format.Write(value, options).Value;
            var docs = SchemaQuill.For<Person>(options).GenerateMarkdown("ref.md").Run();
            Assert.AreEqual(elements, text.Contains("<name>Ana</name>"));
            Assert.AreEqual(!elements, docs.Artifacts["ref.md"].Contains("@name"));
            Assert.AreEqual(value.Name, format.Read<Person>(text, options: options).Value.Name);
            Assert.AreSame(model, SchemaQuill.Analyze<Person>(options with { }).Value);
        });
    }

    [TestMethod]
    public void ReferenceUsesNativeNamesForEachXmlAlternative()
    {
        var result = SchemaQuill.For<XmlFormatTests.NativeChoices>()
            .RequireCompleteDocumentation(false)
            .GenerateMarkdown("xml", ReferenceView.Xml)
            .GenerateMarkdown("model", ReferenceView.Model)
            .Run();
        StringAssert.Contains(result.Artifacts["xml"], "child-leaf");
        StringAssert.Contains(result.Artifacts["xml"], "selected-folder");
        Assert.DoesNotContain("child-leaf", result.Artifacts["model"]);
    }

    [Documentation("Root document.")]
    public class Selective
    {
        [System.Text.Json.Serialization.JsonIgnore]
        [SchemaMember("extra"), SchemaOptional, Documentation("Only for XML.")]
        public Details? Extra { get; set; }
    }

    [Documentation("Private XML details.")]
    public class Details;

    [TestMethod]
    public void SingleFormatReferencesOmitTheEntireIgnoredSubtree()
    {
        var result = SchemaQuill.For<Selective>()
            .GenerateMarkdown("xml", ReferenceView.Xml)
            .GenerateMarkdown("json", ReferenceView.Json)
            .Run();
        StringAssert.Contains(result.Artifacts["xml"], "Private XML details.");
        Assert.DoesNotContain("Private XML details.", result.Artifacts["json"]);
    }

    [TestMethod]
    public void DestinationConflictsAreDetectedBeforeOverwritingAnExistingFile()
    {
        var result = SchemaQuill.For<Person>().GenerateXsd("first").GenerateJsonSchema("blocked/next").Run();
        var directory = Directory.CreateTempSubdirectory("schemaquill-");
        try
        {
            var first = Path.Combine(directory.FullName, "first");
            File.WriteAllText(first, "old");
            File.WriteAllText(Path.Combine(directory.FullName, "blocked"), "obstacle");
            Assert.Throws<IOException>(() => result.WriteTo(directory.FullName));
            Assert.AreEqual("old", File.ReadAllText(first));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void AFileCannotAlsoBeAnOutputDirectory()
    {
        var job = SchemaQuill.For<Person>().GenerateXsd("models/person.xsd").GenerateJsonSchema("models");
        var result = job.Run();
        Assert.IsTrue(result.Failed);
        Assert.IsEmpty(result.Artifacts);
    }

    [TestMethod]
    public void ReferenceLinksLeadToEnumAndAlternativeDefinitions()
    {
        var result = SchemaQuill.For<AnalysisTests.Folder>()
            .RequireCompleteDocumentation(false)
            .GenerateHtml("reference.html")
            .Run();
        result.ThrowIfFailed();
        var html = result.Artifacts["reference.html"];
        StringAssert.Contains(html, "Closed");
        StringAssert.Contains(html, "folder");
        StringAssert.Contains(html, "type");
        StringAssert.Contains(html, "href=\"#state\"");
        StringAssert.Contains(html, "id=\"state\"");
        StringAssert.Contains(html, "href=\"#folder\"");
    }

    [TestMethod]
    public void EveryRendererCanTargetEveryView()
    {
        var job = SchemaQuill.For<Person>().WithExample("A sample", new Person { Name = "Ana" });
        foreach (var view in Enum.GetValues<ReferenceView>())
            job.GenerateHtml($"{view}.html", view).GenerateMarkdown($"{view}.md", view)
                .GenerateHugo($"{view}.hugo.md", view).GenerateLatex($"{view}.tex", view);
        var result = job.Run();
        result.ThrowIfFailed();
        Assert.HasCount(16, result.Artifacts);
        foreach (var (name, body) in result.Artifacts)
        {
            StringAssert.Contains(body, "required");
            StringAssert.Contains(body, "Full");
            Assert.AreEqual(name.StartsWith("Xml") || name.StartsWith("Combined"), body.Contains("@name"), name);
            Assert.AreEqual(!name.StartsWith("Model"), body.Contains("Ana"), name);
            Assert.AreEqual(name.StartsWith("Json") || name.StartsWith("Combined"),
                body.Contains("(json)", StringComparison.OrdinalIgnoreCase), name);
        }
    }

    [TestMethod]
    public void HugoMetadataCanBeSetWithoutDuplicatingThePageTitle()
    {
        var result = SchemaQuill.For<Person>().GenerateHugo("entry.md",
            options: new HugoOptions("Person: guide", "Example guide", 20)).Run();
        var page = result.Artifacts["entry.md"];
        StringAssert.StartsWith(page, "---\ntitle: \"Person: guide\"");
        StringAssert.Contains(page, "weight: 20");
        Assert.DoesNotContain("\n# person\n", page);
    }

    [TestMethod]
    public void StandaloneHtmlEscapesRawMarkupAndKeepsFormatting()
    {
        var result = SchemaQuill.For<Person>().GenerateHtml("sample.html").Run();
        var html = result.Artifacts["sample.html"];
        StringAssert.Contains(html, "<!doctype html>");
        StringAssert.Contains(html, "<strong>name</strong>");
        StringAssert.Contains(html, "<table>");
        StringAssert.Contains(html, "<style>");
        Assert.DoesNotContain("<script>", html);
    }

    [Documentation("""
        A record.

        <!-- format:xml -->
        XML instructions

        ```xml
        <record />
        ```
        <!-- /format -->

        ```json
        {"value":3}
        ```
        """)]
    public class Record;

    [TestMethod]
    public void HandwrittenFragmentsAndRelatedProseRespectTheView()
    {
        var result = SchemaQuill.For<Record>()
            .GenerateMarkdown("xml", ReferenceView.Xml)
            .GenerateMarkdown("json", ReferenceView.Json)
            .GenerateMarkdown("model", ReferenceView.Model)
            .Run();
        StringAssert.Contains(result.Artifacts["xml"], "XML instructions");
        Assert.DoesNotContain("value", result.Artifacts["xml"]);
        StringAssert.Contains(result.Artifacts["json"], "value");
        Assert.DoesNotContain("XML instructions", result.Artifacts["json"]);
        Assert.DoesNotContain("```", result.Artifacts["model"]);
    }

    [TestMethod]
    public void MarkdownShowsMappedNamesAndValidatedExamples()
    {
        var result = SchemaQuill.For<Person>()
            .WithExample("A sample", new Person { Name = "Ana" })
            .GenerateMarkdown("sample.md")
            .Run();
        var reference = result.Artifacts["sample.md"];
        foreach (var part in new[] { "Person", "Full **name**.", "required", "@name", "A sample", "```xml", "```json", "Ana" })
            StringAssert.Contains(reference, part);
    }

    [TestMethod]
    public void InvalidExecutableExampleStopsWritesEvenWhenCoverageIsRelaxed()
    {
        var result = SchemaQuill.For<RuntimeTests.Probe>()
            .RequireCompleteDocumentation(false)
            .AddDataFormat(new RuntimeTests.LineFormat())
            .GenerateSchema("line", "probe.schema")
            .WithExample("invalid multiline", new RuntimeTests.Probe { Code = "two\nlines" })
            .Run();
        Assert.IsTrue(result.Failed);
        Assert.IsTrue(result.Diagnostics.Any(d => d.Code == "LINE02" && d.Message.Contains("invalid multiline")));
        Assert.IsTrue(result.Diagnostics.Any(d => d.Severity == Severity.Warning));
        Assert.ThrowsExactly<SchemaQuillException>(() => result.WriteTo("."));
    }

    [TestMethod]
    public void ConflictingOrEscapingArtifactsNeverReachDisk()
    {
        var result = SchemaQuill.For<Person>()
            .GenerateXsd("models/person.xsd")
            .GenerateXsd("models\\Person.xsd")
            .GenerateXsd("../outside.xsd").Run();
        Assert.IsTrue(result.Failed);
        Assert.HasCount(2, result.Diagnostics);
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Assert.ThrowsExactly<SchemaQuillException>(() => result.WriteTo(directory));
        Assert.IsFalse(Directory.Exists(directory));
    }

    public sealed class NamesRenderer : IDocumentationRenderer
    {
        public Result<string> Render(ReferenceDocument document) => Result<string>.Ok(
            string.Join("|", document.Types.SelectMany(t => t.Members)
                .SelectMany(m => m.Mappings.Select(mapping => $"{mapping.Key}={mapping.Value}"))));
    }

    [TestMethod]
    public void ExternalRendererReceivesOnlyTheSelectedViewsMappings()
    {
        var renderer = new NamesRenderer();
        var result = SchemaQuill.For<Person>()
            .GenerateDocumentation("xml.txt", renderer, ReferenceView.Xml)
            .GenerateDocumentation("json.txt", renderer, ReferenceView.Json)
            .GenerateDocumentation("both.txt", renderer)
            .GenerateDocumentation("model.txt", renderer, ReferenceView.Model)
            .Run();
        result.ThrowIfFailed();
        Assert.AreEqual("xml=@name", result.Artifacts["xml.txt"]);
        Assert.AreEqual("json=name", result.Artifacts["json.txt"]);
        Assert.AreEqual("xml=@name|json=name", result.Artifacts["both.txt"]);
        Assert.AreEqual("", result.Artifacts["model.txt"]);
    }

    [SchemaRoot("person"), Documentation("A person. <script>alert(1)</script>")]
    public class Person
    {
        [SchemaMember("name"), SchemaRequired, Documentation("Full **name**.")]
        public string Name { get; set; } = "";
    }

    [TestMethod]
    public void FluentJobMatchesIndependentGenerator()
    {
        var result = SchemaQuill.For<Person>().GenerateXsd("person.xsd").Run();
        result.ThrowIfFailed();
        var model = SchemaQuill.Analyze<Person>().Value;
        var summary = DocumentationCatalog.Resolve(model).Summaries;
        var expected = new XmlFormat().GenerateSchema(model, summary).Value;
        Assert.AreEqual(expected, result.Artifacts["person.xsd"]);
        Assert.AreEqual(100d, result.Coverage!.Percentage);
    }
}
