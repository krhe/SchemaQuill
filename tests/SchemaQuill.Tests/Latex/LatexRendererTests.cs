namespace SchemaQuill.Tests;

[TestClass]
public class LatexRendererTests
{
    [TestMethod]
    public void UnicodeInLinkTargetsIsPercentEncoded()
    {
        const string markdown = "[City](https://example.org/東)";
        ReferenceDocument document = new("Guide", ReferenceView.Model, [new("Item", "item", markdown, [])], []);

        var tex = new LatexRenderer().Render(document).Value;

        StringAssert.Contains(tex, @"\href{https://example.org/\%E6\%9D\%B1}{City}");
    }

    [TestMethod]
    public void UnsupportedPdfLatexCharactersKeepOriginalScalarsWithReadableFallbacks()
    {
        ReferenceDocument document = new("Sørensen", ReferenceView.Xml,
            [new("Item", "item", "東京 🚀", [])], [new("City", "xml", "東京")]);

        var tex = new LatexRenderer().Render(document).Value;

        StringAssert.Contains(tex, "Sørensen");
        StringAssert.Contains(tex, @"\sqUnicode{東}{U+6771}");
        StringAssert.Contains(tex, @"\sqUnicode{🚀}{U+1F680}");
        Assert.DoesNotContain("\uFFFD", tex);
    }

    [TestMethod]
    public void LongIdentifiersBreakInHeadingsMappingsAndInlineCodeWithoutChangingDestinations()
    {
        var name = new string('W', 100);
        ReferenceMember member = new(name, name, "required", "", $"`{name}`",
            new Dictionary<string, string> { ["xml"] = name }, [new(name, name)]);
        ReferenceDocument document = new("Guide", ReferenceView.Xml,
            [new(name, name, $"[docs](https://example.org/{name})", [member])], []);

        var tex = new LatexRenderer().Render(document).Value;

        StringAssert.Contains(tex, @"\hypertarget{" + name + "}");
        StringAssert.Contains(tex, @"\begin{document}\raggedright");
        StringAssert.Contains(tex, @"\href{https://example.org/" + name + "}{docs}");
        Assert.DoesNotContain(@"\subsection*{" + name + "}", tex);
        Assert.DoesNotContain(@"\subsubsection*{" + name + "}", tex);
        Assert.DoesNotContain(@"\texttt{" + name + "}", tex);
        Assert.DoesNotContain(@"\hyperlink{" + name + "}{" + name + "}", tex);
        StringAssert.Contains(tex, @"\allowbreak{}");
    }

    [TestMethod]
    public void NestedListFormattingPreservesLocalTypeLinks()
    {
        const string markdown = """
            - Outer
              1. **See [*this* item](#item).**
            """;
        ReferenceDocument document = new("Guide", ReferenceView.Model, [new("Item", "item", markdown, [])], []);

        var tex = new LatexRenderer().Render(document).Value;

        StringAssert.Contains(tex, @"\begin{itemize}");
        StringAssert.Contains(tex, @"\begin{enumerate}");
        StringAssert.Contains(tex, @"\item \textbf{See \hyperlink{item}{\emph{this} item}.}");
    }

    [TestMethod]
    public void PipeTablesRenderHeadersAndEscapedFormattedCells()
    {
        const string markdown = """
            | Name | Value |
            | --- | --- |
            | **A&B** | `\end{tabular}` |
            """;
        ReferenceDocument document = new("Guide", ReferenceView.Model, [new("Item", "item", markdown, [])], []);

        var tex = new LatexRenderer().Render(document).Value;

        StringAssert.Contains(tex, @"\begin{tabular}");
        StringAssert.Contains(tex, @"\textbf{Name} & \textbf{Value}");
        StringAssert.Contains(tex, @"\textbf{A\&B} & \texttt{\textbackslash{}end\{tabular\}}");
        StringAssert.Contains(tex, @"\end{tabular}");
    }

    [TestMethod]
    public void LongExampleTokensCanBreakInsideTheTextWidth()
    {
        ReferenceDocument document = new("Guide", ReferenceView.Xml, [],
            [new("Long", "xml", new string('a', 100))]);
        var text = new LatexRenderer().Render(document).Value;
        StringAssert.Contains(text, @"\allowbreak");
    }

    [TestMethod]
    public void StandaloneDocumentEscapesModelTextAndLinksToTypeAnchors()
    {
        ReferenceMember member = new("A&B", "Item[]", "required", "Short.", "Body.",
            new Dictionary<string, string> { ["xml"] = "@item_name" }, [new("Item", "item")]);
        ReferenceDocument document = new("Data #1", ReferenceView.Combined,
            [new("Item", "item", "100% complete.", [member])], []);

        var tex = new LatexRenderer().Render(document).Value;
        StringAssert.StartsWith(tex, @"\documentclass");
        StringAssert.Contains(tex, @"Data \#1");
        StringAssert.Contains(tex, @"\hypertarget{item}");
        StringAssert.Contains(tex, @"100\% complete.");
        StringAssert.Contains(tex, @"A\&B");
        StringAssert.Contains(tex, "Item[]");
        StringAssert.Contains(tex, "required");
        StringAssert.Contains(tex, @"@item\_name");
        StringAssert.Contains(tex, @"\hyperlink{item}{Item}");
        StringAssert.Contains(tex, "Short.");
        StringAssert.Contains(tex, "Body.");
        StringAssert.EndsWith(tex.TrimEnd(), @"\end{document}");
    }

    [TestMethod]
    public void MarkdownRendersFormattingListsAndCodeAsLatex()
    {
        const string markdown = """
            **Hello** and *world*. Use `a_b` or [docs](https://example.org).

            - More
            - Less

            1. Start
            2. Stop

            ```xml
            <example id="a_b"/>
            ```
            """;
        ReferenceDocument document = new("Guide", ReferenceView.Model, [new("Item", "item", markdown, [])], []);

        var tex = new LatexRenderer().Render(document).Value;
        StringAssert.Contains(tex, @"\textbf{Hello}");
        StringAssert.Contains(tex, @"\emph{world}");
        StringAssert.Contains(tex, @"\texttt{a\_b}");
        StringAssert.Contains(tex, @"\href{https://example.org}{docs}");
        StringAssert.Contains(tex, @"\begin{itemize}");
        StringAssert.Contains(tex, @"\item More");
        StringAssert.Contains(tex, @"\begin{enumerate}");
        StringAssert.Contains(tex, @"\item Start");
        StringAssert.Contains(tex, @"<example id=""a\_b""/>");
    }

    [TestMethod]
    public void ExamplesPreserveIndentationAndTreatLatexCommandsAsText()
    {
        ReferenceExample example = new("A&B", "json", "{\n  \"x\": \"\\end{document}\"\n}");
        ReferenceDocument document = new("Guide", ReferenceView.Json, [], [example]);

        var tex = new LatexRenderer().Render(document).Value;
        StringAssert.Contains(tex, @"A\&B");
        StringAssert.Contains(tex, "json");
        StringAssert.Contains(tex, @"\textbackslash{}end\{document\}");
        StringAssert.Contains(tex, "\\ \\ \"x\"");
    }
}
