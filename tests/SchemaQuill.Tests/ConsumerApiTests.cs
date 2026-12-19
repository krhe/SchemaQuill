using SchemaQuill;
using SchemaQuill.Tests;

namespace ExternalConsumer;

[TestClass]
public class ConsumerApiTests
{
    [TestMethod]
    public void LibraryShipsIntelliSenseForThePublicEntryPoint()
    {
        var path = Path.ChangeExtension(typeof(Quill).Assembly.Location, ".xml");
        Assert.IsTrue(File.Exists(path));
        var api = System.Xml.Linq.XDocument.Load(path);
        Assert.IsTrue(api.Descendants("member").Any(m =>
            (string?)m.Attribute("name") == "T:SchemaQuill.Quill" && m.Element("summary") != null));
    }

    [TestMethod]
    public void OneNamespaceImportIsEnoughToAnalyzeAndGenerate()
    {
        var model = Quill.Analyze<GenerationTests.Person>().Value;
        Assert.AreEqual("person", model.Name);
        var job = Quill.For<GenerationTests.Person>().GenerateXsd("person.xsd").Run();
        job.ThrowIfFailed();
        Assert.HasCount(1, job.Artifacts);
    }
}
