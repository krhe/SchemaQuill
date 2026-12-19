using System.Xml.Linq;

namespace SchemaQuill.Tests;

[TestClass]
public class XmlPrettifyTests
{
    private readonly XmlFormat xml = new();

    [TestMethod]
    public void IndentsElementsAndAttributesPreservingDocumentMarkupAndMixedText()
    {
        const string input = "<?xml version='1.0' encoding='utf-16'?><?author Ana?><doc id='1' lang='en'>" +
            "<text>Keep <b>mixed</b> text.</text><item id='2'/></doc>";

        var result = xml.Prettify(input);

        Assert.AreEqual("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<?author Ana?>\n" +
            "<doc\n    id=\"1\"\n    lang=\"en\">\n    <text>Keep <b>mixed</b> text.</text>\n" +
            "    <item\n        id=\"2\" />\n</doc>\n", result.Value);
    }

    [TestMethod]
    public void ReplacesLayoutWhitespaceOnceAndRetainsSignificantWhitespace()
    {
        const string input = "\n<doc> \r\n <a>  </a>  <b xml:space='preserve'>  <c/> </b> </doc>\n";

        var formatted = xml.Prettify(input).Value;

        Assert.AreEqual("<doc>\n    <a>  </a>\n    <b\n        xml:space=\"preserve\">  <c /> </b>\n</doc>\n", formatted);
        Assert.AreEqual(formatted, xml.Prettify(formatted).Value);
    }

    [TestMethod]
    public void NormalizesCommentsByDepthAndPreservesInteriorBlankLines()
    {
        const string input = "<!----><doc><!-- \nfirst\n --><text>Keep <!--\r\nnote\r\n \r\n more\n--> text.</text></doc>";

        var formatted = xml.Prettify(input).Value;

        Assert.AreEqual("<!---->\n<doc>\n    <!-- first -->\n    <text>Keep <!--\n" +
            "            note\n\n            more\n        --> text.</text>\n</doc>\n", formatted);
        Assert.AreEqual(formatted, xml.Prettify(formatted).Value);
    }

    [TestMethod]
    [DataRow("<x>\n</y>", 100)]
    [DataRow("<!DOCTYPE x><x/>", 100)]
    [DataRow("<x/>", 3)]
    public void ReportsParserFailuresAsXmlDiagnostics(string document, int limit)
    {
        var result = new XmlFormat(limit).Prettify(document);

        Assert.IsTrue(result.Failed);
        Assert.AreEqual("SQ2003", result.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void DoesNotInsertWhitespaceBeforeLeadingInlineMarkup()
    {
        const string input = "<doc><text><b>Hello</b> world</text><text xml:space='preserve'><x/></text></doc>";

        var formatted = xml.Prettify(input).Value;

        StringAssert.Contains(formatted, "<text><b>Hello</b> world</text>");
        StringAssert.Contains(formatted, "xml:space=\"preserve\"><x /></text>");
    }

    [TestMethod]
    public void IndentsMultilineCommentsEvenWhenTheyAreTheOnlyChild()
    {
        const string input = "<doc>   <!--\n      first\n   second\n -->  </doc>";

        var formatted = xml.Prettify(input).Value;

        Assert.AreEqual("<doc>\n    <!--\n        first\n        second\n    -->\n</doc>\n", formatted);
    }

    [TestMethod]
    public void PreservesCharacterDataRepresentedByReferences()
    {
        const string input = "<doc><b/>x&#13;y<space><b/>&#160;</space></doc>";

        var formatted = xml.Prettify(input).Value;

        Assert.AreEqual("x\ry\u00a0", XElement.Parse(formatted).Value);
    }
}
