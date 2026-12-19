using System.Text;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace SchemaQuill;

/// <summary>Renders a reference document as standalone LaTeX source.</summary>
/// <remarks>
/// pdfLaTeX displays characters outside the supported Latin range as Unicode code points.
/// With XeLaTeX or LuaLaTeX, select fonts with the required glyphs for the original characters.
/// </remarks>
public sealed class LatexRenderer : IDocumentationRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();

    /// <summary>Formats the selected types, Markdown descriptions, links and examples as escaped LaTeX.</summary>
    public Result<string> Render(ReferenceDocument document)
    {
        var tex = new StringBuilder();
        tex.AppendLine(@"\documentclass[11pt]{article}")
            .AppendLine(@"\ifdefined\pdftexversion")
            .AppendLine(@"  \usepackage[T1]{fontenc}")
            .AppendLine(@"  \newcommand{\sqUnicode}[2]{#2\allowbreak{}}")
            .AppendLine(@"\else")
            .AppendLine(@"  \usepackage{fontspec}")
            .AppendLine(@"  \newcommand{\sqUnicode}[2]{#1}")
            .AppendLine(@"\fi")
            .AppendLine(@"\usepackage[margin=1in]{geometry}")
            .AppendLine(@"\usepackage{parskip}")
            .AppendLine(@"\usepackage[colorlinks=true,linkcolor=blue,urlcolor=blue]{hyperref}")
            .AppendLine(@"\begin{document}\raggedright")
            .AppendLine(@"\section*{" + Escape(document.Title) + "}");

        foreach (var (provider, root) in document.RootMappings)
            tex.AppendLine(@"\textbf{" + Escape(provider.ToUpperInvariant()) + @" root} \texttt{" + Escape(root) + "}");
        foreach (var type in document.Types)
        {
            tex.AppendLine(@"\hypertarget{" + Anchor(type.Anchor) + "}{}")
                .AppendLine(@"\subsection*{" + Escape(type.Name) + "}")
                .AppendLine(RenderMarkdown(type.Body));
            foreach (var member in type.Members)
            {
                tex.AppendLine(@"\subsubsection*{" + Escape(member.Name) + "}")
                    .Append(@"\texttt{" + Escape(member.TypeName) + "} ")
                    .AppendLine(Escape(member.Usage));
                foreach (var (format, mapping) in member.Mappings)
                    tex.AppendLine(@"\quad " + Escape(format) + @" \texttt{" + Escape(mapping) + "}");
                foreach (var link in member.Links)
                    tex.AppendLine(@"\quad \hyperlink{" + Anchor(link.Anchor) + "}{" + Escape(link.Label) + "}");

                tex.AppendLine();
                if (!member.Body.StartsWith(member.Summary, StringComparison.Ordinal))
                    tex.AppendLine(RenderMarkdown(member.Summary)).AppendLine();
                tex.AppendLine(RenderMarkdown(member.Body));
            }
        }
        foreach (var example in document.Examples)
        {
            tex.AppendLine(@"\subsection*{" + Escape(example.Title) + " (" + Escape(example.Format) + ")}");
            RenderCode(tex, example.Text);
        }
        if (document.Coverage is { } coverage)
        {
            tex.AppendLine(@"\subsection*{Documentation coverage}")
                .AppendLine($"{coverage.Documented} of {coverage.Total} entries documented.");
            foreach (var member in coverage.Missing)
                tex.AppendLine(@"\par Missing \texttt{" + Escape(DocumentationCatalog.MemberName(member)) + "}");
        }
        tex.AppendLine(@"\end{document}");
        return Result<string>.Ok(tex.ToString());
    }

    private static string RenderMarkdown(string markdown)
    {
        var tex = new StringBuilder();
        RenderBlocks(tex, Markdown.Parse(markdown, Pipeline));
        return tex.ToString();
    }

    private static void RenderBlocks(StringBuilder tex, ContainerBlock blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Table table:
                    RenderTable(tex, table);
                    break;
                case ListBlock list:
                    var environment = list.IsOrdered ? "enumerate" : "itemize";
                    tex.AppendLine(@"\begin{" + environment + "}");
                    foreach (var item in list.OfType<ListItemBlock>())
                    {
                        tex.Append(@"\item ");
                        RenderBlocks(tex, item);
                    }
                    tex.AppendLine(@"\end{" + environment + "}");
                    break;
                case ContainerBlock children:
                    RenderBlocks(tex, children);
                    break;
                case LeafBlock { Inline: { } inline }:
                    var content = RenderInlines(inline);
                    tex.AppendLine(block is HeadingBlock ? @"\textbf{" + content + "}" : content).AppendLine();
                    break;
                case CodeBlock code:
                    RenderCode(tex, code.Lines.ToString());
                    break;
                case LeafBlock leaf:
                    tex.AppendLine(Escape(leaf.Lines.ToString()));
                    break;
            }
        }
    }

    private static void RenderTable(StringBuilder tex, Table table)
    {
        int columns = table.OfType<TableRow>().Max(row => row.Count);
        tex.AppendLine(@"\par\noindent\begin{tabular}{*{" + columns +
            @"}{p{\dimexpr\linewidth/" + columns + @"-2\tabcolsep\relax}}}");
        foreach (var row in table.OfType<TableRow>())
        {
            var cells = row.OfType<TableCell>().Select(cell =>
            {
                var content = string.Join(" ", cell.OfType<LeafBlock>()
                    .Select(block => block.Inline is null ? "" : RenderInlines(block.Inline)));
                return row.IsHeader ? @"\textbf{" + content + "}" : content;
            });
            tex.AppendLine(string.Join(" & ", cells) + @" \tabularnewline");
            if (row.IsHeader) tex.AppendLine(@"\hline");
        }
        tex.AppendLine(@"\end{tabular}\par");
    }

    private static string RenderInlines(ContainerInline inlines)
    {
        var tex = new StringBuilder();
        foreach (var inline in inlines)
            tex.Append(inline switch
            {
                LiteralInline literal => Escape(literal.Content.ToString()),
                CodeInline code => @"\texttt{" + Escape(code.Content) + "}",
                LineBreakInline line => line.IsHard ? @"\newline " : " ",
                EmphasisInline emphasis => (emphasis.DelimiterCount == 2 ? @"\textbf{" : @"\emph{") +
                    RenderInlines(emphasis) + "}",
                LinkInline link when link.Url is ['#', _, ..] =>
                    @"\hyperlink{" + Anchor(link.Url[1..]) + "}{" + RenderInlines(link) + "}",
                LinkInline link when Uri.TryCreate(link.Url, UriKind.Absolute, out var url)
                    && url.Scheme is "http" or "https" => @"\href{" + Escape(link.Url!, isUrl: true) + "}{" + RenderInlines(link) + "}",
                ContainerInline children => RenderInlines(children),
                _ => Escape(inline.ToString() ?? "")
            });
        return tex.ToString();
    }

    private static void RenderCode(StringBuilder tex, string code)
    {
        tex.AppendLine(@"\begingroup\small\ttfamily\raggedright");
        foreach (var line in code.ReplaceLineEndings("\n").Split('\n'))
        {
            var expanded = line.Replace("\t", "    ");
            var content = expanded.TrimStart(' ');
            tex.Append(@"\noindent ");
            for (int i = 0; i < expanded.Length - content.Length; i++) tex.Append(@"\ ");
            tex.AppendLine(Escape(content) + @"\par");
        }
        tex.AppendLine(@"\endgroup");
    }

    private static string Anchor(string name) =>
        name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? name : Convert.ToHexString(Encoding.UTF8.GetBytes(name));

    private static string Escape(string value, bool isUrl = false)
    {
        var text = new StringBuilder();
        int run = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune)) run = 0;
            else if (!isUrl && run++ == 20)
            {
                text.Append(@"\allowbreak{}");
                run = 1;
            }
            text.Append(rune.Value switch
            {
                '\\' => @"\textbackslash{}",
                '^' => @"\textasciicircum{}",
                '~' => @"\textasciitilde{}",
                '#' or '$' or '%' or '&' or '_' or '{' or '}' => "\\" + rune,
                >= ' ' and <= '~' or '\t' or '\n' or '\r' => rune.ToString(),
                _ when isUrl && !rune.IsAscii => Uri.EscapeDataString(rune.ToString()).Replace("%", @"\%"),
                >= 0xC0 and <= 0xFF when Rune.IsLetter(rune) => rune.ToString(),
                < 0xA0 => $"U+{rune.Value:X4}",
                _ => @"\sqUnicode{" + rune + "}{U+" + rune.Value.ToString("X4") + "}"
            });
        }
        return text.ToString();
    }
}
