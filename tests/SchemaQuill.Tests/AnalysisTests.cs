[assembly: DoNotParallelize]

namespace SchemaQuill.Tests;

[TestClass]
public class AnalysisTests
{
    public struct StructValue
    {
        [SchemaIgnore] public string Secret { get; set; }
    }

    public class UnsafeShape
    {
        [SchemaMember, SchemaRequired, System.Xml.Serialization.XmlElement]
        public StructValue Value { get; set; } = new() { Secret = "private" };
    }

    public class NestedLists
    {
        [SchemaMember, SchemaRequired] public Hidden[][] Items { get; set; } = [[new()]];
    }

    [TestMethod]
    public void XmlNeverExpandsMembersOutsideTheAnalyzedTypeGraph()
    {
        var xml = new XmlFormat();
        void Check<T>(T value)
        {
            var model = Quill.Analyze<T>().Value;
            Assert.IsTrue(xml.Serialize(model, value!).Failed, typeof(T).Name);
            Assert.IsTrue(xml.GenerateSchema(model).Failed, typeof(T).Name);
        }
        Check(new UnsafeShape());
        Check(new NestedLists());
        Check(new StructValue { Secret = "private" });
    }

    public class Visible
    {
        [SchemaMember, SchemaRequired] public string Id { get; set; } = "public";
    }
    public class Concealed : Visible
    {
        [SchemaIgnore] public new string Id { get; set; } = "private";
    }
    public class Siblings
    {
        [SchemaMember, SchemaRequired] public Visible Parent { get; set; } = new();
        [SchemaMember, SchemaRequired] public Concealed Child { get; set; } = new();
    }

    [TestMethod]
    public void HidingAnExportedBaseMemberCannotDiscloseTheNewValue()
    {
        var xml = new XmlFormat();
        var model = Quill.Analyze<Siblings>().Value;
        Assert.IsTrue(xml.GenerateSchema(model).Failed);
        Assert.IsTrue(xml.Serialize(model, new Siblings()).Failed);
    }

    public class PopulatedOnly
    {
        [SchemaMember, SchemaRequired, SchemaNullable] public List<int> Items { get; } = [];
    }

    [TestMethod]
    public void NullCollectionsNeedAnInputBindingThatCanReplaceTheCollection()
    {
        var result = Quill.Analyze<PopulatedOnly>();
        Assert.IsTrue(result.Failed);
        Assert.AreEqual("PopulatedOnly.Items", result.Diagnostics.Single().Member);
    }

    public class BaseRecord
    {
        [SchemaIgnore] public string Secret { get; set; } = "base";
    }

    public class Hidden : BaseRecord
    {
        [SchemaIgnore] public new string Secret { get; set; } = "ignored";
    }

    [TestMethod]
    public void HiddenBaseMembersCannotEscapeExclusion()
    {
        var written = new XmlFormat().Write(new Hidden());
        Assert.IsTrue(written.Failed || !written.Value.Contains("Secret"));
    }

    public class FixedPrice
    {
        [SchemaMember("price"), SchemaRequired]
        public int Price { get; } = 7;
    }

    [TestMethod]
    public void RequiredScalarWithoutAnInputBindingCannotDisappearSilently()
    {
        var analysis = SchemaQuill.Analyze<FixedPrice>();
        Assert.IsTrue(analysis.Failed);
        Assert.AreEqual("FixedPrice.Price", analysis.Diagnostics.Single().Member);
        Assert.IsTrue(new JsonFormat().Read<FixedPrice>("""{"price":99}""").Failed);
        Assert.IsTrue(new XmlFormat().Write(new FixedPrice()).Failed);
    }

    public class DirectoryModel
    {
        [SchemaMember, SchemaRequired] public Dictionary<string, int> Entries { get; set; } = [];
    }

    [TestMethod]
    public void UnsupportedDictionariesCannotBeMistakenForArrays()
    {
        var result = SchemaQuill.Analyze<DirectoryModel>();
        Assert.IsTrue(result.Failed);
        Assert.AreEqual("DirectoryModel.Entries", result.Diagnostics.Single().Member);
    }

    public class InvalidMappings
    {
        [SchemaMember("code"), SchemaRequired, SchemaOptional] public string Code { get; set; } = "";
        [SchemaMember("count"), SchemaNullable, SchemaOptional] public int Count { get; set; }
        [SchemaMember("same"), SchemaRequired] public string First { get; set; } = "";
        [SchemaMember("same"), SchemaRequired] public string Last { get; set; } = "";
        [SchemaMember("items"), SchemaOptional, SchemaChoice("invalid", typeof(Person))]
        public List<Entry> Items { get; set; } = [];
    }

    [TestMethod]
    public void ConflictsAreReportedTogetherBeforeProviderSelection()
    {
        var result = SchemaQuill.Analyze<InvalidMappings>();
        CollectionAssert.IsSubsetOf(new[] { "InvalidMappings.Code", "InvalidMappings.Count",
            "InvalidMappings.Last", "InvalidMappings.Items" }, result.Diagnostics.Select(d => d.Member).ToArray());
    }

    public abstract class Entry
    {
        [SchemaMember("label"), SchemaRequired] public string Label { get; set; } = "";
    }

    public enum State { New, Closed }
    public class Folder : Entry
    {
        [SchemaMember("state"), SchemaOptional, SchemaNullable] public State? State { get; set; }

        [SchemaMember("entries"), SchemaRequired, SchemaChoice("folder", typeof(Folder))]
        public List<Entry> Entries { get; } = [];
    }

    [TestMethod]
    public void RecursiveCollectionHasOneDefinitionWithInheritedAndNullableMembers()
    {
        var model = SchemaQuill.Analyze<Folder>().Value;
        var folder = model.Types[typeof(Folder)];
        var entries = folder.Members.Single(x => x.Name == "entries");
        Assert.IsTrue(entries.IsCollection);
        Assert.AreEqual(typeof(Entry), entries.ValueType);
        Assert.AreEqual(typeof(Folder), entries.Choices.Single().Type);
        Assert.IsTrue(folder.Members.Single(x => x.Name == "state").Nullable);
        Assert.IsTrue(model.Types.ContainsKey(typeof(State)));
        Assert.IsTrue(folder.Members.Any(x => x.Name == "label"));
    }

    public class Configuration
    {
        [SchemaMember("code")] public string Code { get; set; } = "";
        [SchemaIgnore] public string Secret { get; set; } = "";
        public int Count { get; set; }
    }

    [TestMethod]
    public void PresenceAndMappingPoliciesAreIndependent()
    {
        var strict = SchemaQuill.Analyze<Configuration>();
        CollectionAssert.AreEquivalent(new[] { "Configuration.Code", "Configuration.Count" },
            strict.Diagnostics.Select(d => d.Member).ToArray());
        var options = new SchemaOptions { Unmapped = Unmapped.Include, Presence = Presence.Optional };
        var members = SchemaQuill.Analyze<Configuration>(options).Value.Types[typeof(Configuration)].Members;
        Assert.HasCount(2, members);
        Assert.IsTrue(members.All(m => !m.Required));
        var narrower = options with { Unmapped = Unmapped.Ignore, Presence = Presence.Required };
        Assert.IsTrue(SchemaQuill.Analyze<Configuration>(narrower).Value.Types[typeof(Configuration)].Members.Single().Required);
    }

    public class UnmappedType
    {
        public int Age { get; set; }
    }

    [TestMethod]
    public void MissingMappingIdentifiesPropertyAndAllowsExceptionConversion()
    {
        var result = SchemaQuill.Analyze<UnmappedType>();
        Assert.IsTrue(result.Failed);
        Assert.AreEqual("UnmappedType.Age", result.Diagnostics.Single().Member);
        var exception = Assert.ThrowsExactly<SchemaQuillException>(result.ThrowIfFailed);
        StringAssert.Contains(exception.Message, "UnmappedType.Age");
    }

    [SchemaRoot("person")]
    public class Person
    {
        [SchemaMember("name"), SchemaRequired]
        public string Name { get; set; } = "";
    }

    [TestMethod]
    public void AnalysisExposesSharedNameAndPresence()
    {
        var model = SchemaQuill.Analyze<Person>().Value;
        Assert.AreEqual("person", model.Name);
        var member = model.Types[typeof(Person)].Members.Single();
        Assert.AreEqual("name", member.Name);
        Assert.IsTrue(member.Required);
    }
}
