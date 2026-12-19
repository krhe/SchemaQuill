namespace SchemaQuill.Tests;

[TestClass]
public class DocumentationCatalogTests
{
    [Documentation("# Title\n\nFirst **line**.\nSecond line.\n\nMore.")]
    public class Article;

    [TestMethod]
    public void FirstMarkdownParagraphSuppliesTheDefaultSummary()
    {
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Article>().Value);
        Assert.AreEqual("First **line**.\nSecond line.", catalog.Summaries[typeof(Article)]);
        Assert.AreEqual("# Title\n\nFirst **line**.\nSecond line.\n\nMore.", catalog.Bodies[typeof(Article)]);
    }

    [Documentation("One.\n\nTwo.\n\n<!-- DETAILED -->\n\nThree.")]
    public class Details;

    [TestMethod]
    public void DetailedMarkerIncludesAllIntroductoryParagraphsAndDisappearsFromBody()
    {
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Details>().Value);
        Assert.AreEqual("One.\n\nTwo.", catalog.Summaries[typeof(Details)]);
        Assert.AreEqual("One.\n\nTwo.\n\nThree.", catalog.Bodies[typeof(Details)]);
    }

    [Summary("An *override*."), Documentation("Introduction.<!-- DETAILED -->Details.")]
    public class Override;

    [TestMethod]
    public void ExplicitSummaryOverridesTheMarkerWithoutReplacingTheBody()
    {
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Override>().Value);
        Assert.AreEqual("An *override*.", catalog.Summaries[typeof(Override)]);
        Assert.AreEqual("Introduction.\n\nDetails.", catalog.Bodies[typeof(Override)]);
    }

    [Summary("An order.")]
    public class Order
    {
        [SchemaMember, SchemaRequired, Documentation("Current state.")]
        public State Status { get; set; }
        [SchemaIgnore] public int Cache { get; set; }
    }

    [Documentation("Available states.")]
    public enum State
    {
        [Documentation("In progress.")] Active,
        [Documentation(" ")] Closed
    }

    [TestMethod]
    public void CoverageRequiresEveryMappedMemberAndEnumValueByDefault()
    {
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Order>().Value);
        Assert.AreEqual("An order.", catalog.Bodies[typeof(Order)]);
        Assert.AreEqual(5, catalog.Coverage.Total);
        Assert.AreEqual(4, catalog.Coverage.Documented);
        Assert.AreEqual(80d, catalog.Coverage.Percentage);
        Assert.AreEqual(typeof(State).GetField("Closed"), catalog.Coverage.Missing.Single());
        var diagnostic = catalog.Diagnostics.Single();
        Assert.AreEqual(Severity.Error, diagnostic.Severity);
        Assert.AreEqual("State.Closed", diagnostic.Member);
    }

    [TestMethod]
    public void RelaxingCoverageReportsMissingDocumentationAsWarnings()
    {
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Order>().Value, requireComplete: false);
        Assert.AreEqual(Severity.Warning, catalog.Diagnostics.Single().Severity);
        Assert.AreEqual(80d, catalog.Coverage.Percentage);
    }

    [DocumentationReference("shared")]
    public class Reuse
    {
        [SchemaMember, SchemaRequired, Documentation("shared", "A *name*.\n\nExtra.")]
        public string Name { get; set; } = "";
    }

    [TestMethod]
    public void ForwardReferencesResolveAcrossTheWholeModel()
    {
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Reuse>().Value);
        Assert.IsEmpty(catalog.Diagnostics);
        Assert.AreEqual("A *name*.", catalog.Summaries[typeof(Reuse)]);
        Assert.AreEqual("A *name*.\n\nExtra.", catalog.Bodies[typeof(Reuse)]);
        Assert.AreEqual(100d, catalog.Coverage.Percentage);
    }

    [DocumentationReference("shared")]
    public class Missing;

    [TestMethod]
    public void MissingReferenceStaysAnErrorAndCannotLeakFromAnEarlierCatalog()
    {
        DocumentationCatalog.Resolve(SchemaQuill.Analyze<Reuse>().Value);
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Missing>().Value, requireComplete: false);
        var diagnostic = catalog.Diagnostics.Single();
        Assert.AreEqual("Missing", diagnostic.Member);
        Assert.AreEqual(Severity.Error, diagnostic.Severity);
        StringAssert.Contains(diagnostic.Message, "shared");
        Assert.AreEqual(0, catalog.Coverage.Documented);
    }

    [DocumentationReference("topic")]
    public class Conflict
    {
        [SchemaMember, SchemaRequired, Documentation("topic", "One.")]
        public int A { get; set; }
        [SchemaMember, SchemaRequired, Documentation("topic", "Two.")]
        public int B { get; set; }
    }

    [TestMethod]
    public void ConflictingDefinitionsIdentifyBothSourcesAndPreventArbitraryResolution()
    {
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Conflict>().Value);
        var issue = catalog.Diagnostics.Single();
        Assert.AreEqual(Severity.Error, issue.Severity);
        StringAssert.Contains(issue.Message, "topic");
        StringAssert.Contains(issue.Message, "Conflict.A");
        StringAssert.Contains(issue.Message, "Conflict.B");
        Assert.IsFalse(catalog.Bodies.ContainsKey(typeof(Conflict)));
    }

    [DocumentationFile("order.md")]
    public class External;

    [TestMethod]
    public void FileDocumentationUsesTheSuppliedBaseDirectory()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "order.md"), "From **disk**.\n\nExtra.");
            var model = SchemaQuill.Analyze<External>().Value;
            var catalog = DocumentationCatalog.Resolve(model, directory.FullName);
            Assert.AreEqual("From **disk**.", catalog.Summaries[typeof(External)]);
            Assert.IsEmpty(catalog.Diagnostics);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [DocumentationFile("../outside.md")]
    public class Outside;

    [TestMethod]
    public void FilesMustResolveInsideAnExplicitBaseDirectory()
    {
        var noBase = DocumentationCatalog.Resolve(SchemaQuill.Analyze<External>().Value);
        StringAssert.Contains(noBase.Diagnostics.Single().Message, "base directory");
        var outside = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Outside>().Value, Path.GetTempPath());
        StringAssert.Contains(outside.Diagnostics.Single().Message, "outside.md");
        Assert.AreEqual(0, outside.Coverage.Documented);
        var missing = DocumentationCatalog.Resolve(SchemaQuill.Analyze<External>().Value, Path.GetRandomFileName());
        StringAssert.Contains(missing.Diagnostics.Single().Message, "order.md");
    }

    [DocumentationResource("SchemaQuill.Tests.Documentation.Topic.md")]
    public class Embedded
    {
        [SchemaMember, SchemaRequired, DocumentationResource("absent.md")]
        public int Count { get; set; }
    }

    [TestMethod]
    public void ResourcesResolveInTheDeclaringAssemblyAndMissingNamesAreReported()
    {
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Embedded>().Value);
        Assert.AreEqual("Embedded **topic**.", catalog.Bodies[typeof(Embedded)]);
        var diagnostic = catalog.Diagnostics.Single();
        Assert.AreEqual("Embedded.Count", diagnostic.Member);
        StringAssert.Contains(diagnostic.Message, "absent.md");
    }

    [Documentation("Inline."), DocumentationResource("SchemaQuill.Tests.Documentation.Topic.md")]
    public class Ambiguous;

    [TestMethod]
    public void CompetingSourcesOnOneMemberProduceAnError()
    {
        var catalog = DocumentationCatalog.Resolve(SchemaQuill.Analyze<Ambiguous>().Value);
        Assert.AreEqual(Severity.Error, catalog.Diagnostics.Single().Severity);
        Assert.AreEqual(0, catalog.Coverage.Documented);
    }
}
