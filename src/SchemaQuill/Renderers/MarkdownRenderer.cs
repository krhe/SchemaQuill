using System.Text;
using System.Text.RegularExpressions;

namespace SchemaQuill;

/// <summary>Produces Markdown with linked sections, tables and fenced examples.</summary>
public sealed class MarkdownRenderer : IDocumentationRenderer
{
    /// <summary>Renders a Markdown reference with a document title.</summary>
    public Result<string> Render(ReferenceDocument document) => Result<string>.Ok(Format(document));

    internal static string Format(ReferenceDocument document, bool includeTitle = true)
    {
        var output = new StringBuilder();
        if (includeTitle) output.AppendLine($"# {Label(document.Title)}").AppendLine();
        foreach (var type in document.Types)
        {
            output.AppendLine($"## {Label(type.Name)}").AppendLine();
            if (ReferenceEquals(type, document.Types[0]))
                foreach (var (format, root) in document.RootMappings)
                    output.AppendLine($"**{Label(format.ToUpperInvariant())} root** {Code(root)}").AppendLine();
            if (type.Body.Length > 0) output.AppendLine(type.Body).AppendLine();
            if (type.Members.Count == 0) continue;
            var formats = type.Members.SelectMany(m => m.Mappings.Keys).Distinct().ToList();
            string[] headings = ["Member", "Type", "Use", .. formats.Select(f => f.ToUpperInvariant()), "Description"];
            void Row(params IEnumerable<string> cells) =>
                output.Append("| ").AppendJoin(" | ", cells.Select(Cell)).AppendLine(" |");
            Row(headings);
            Row(headings.Select(_ => "---"));
            foreach (var member in type.Members)
            {
                var links = string.Join(", ", member.Links.Select(l => $"[{Label(l.Label)}](#{l.Anchor})"));
                Row([Code(member.Name), links.Length == 0 ? Code(member.TypeName) : links, member.Usage,
                    .. formats.Select(f => member.Mappings.TryGetValue(f, out var name) ? Code(name) : "—"),
                    member.Summary]);
            }
            output.AppendLine();
            foreach (var member in type.Members.Where(m => m.Body.Length > 0 && m.Body != m.Summary))
                output.AppendLine($"### {Code(member.Name)}").AppendLine().AppendLine(member.Body).AppendLine();
        }

        foreach (var example in document.Examples)
        {
            var fence = Fence(example.Text, 3);
            output.AppendLine($"## {Label(example.Title)} ({Label(example.Format.ToUpperInvariant())})").AppendLine()
                .AppendLine(fence + example.Format).AppendLine(example.Text).AppendLine(fence).AppendLine();
        }
        if (document.Coverage is { } coverage)
        {
            output.AppendLine("## Documentation coverage").AppendLine()
                .AppendLine($"{coverage.Documented} of {coverage.Total} entries documented.").AppendLine();
            foreach (var member in coverage.Missing)
                output.AppendLine($"- Missing {Code(DocumentationCatalog.MemberName(member))}");
        }
        return output.ToString().ReplaceLineEndings("\n").TrimEnd() + "\n";
    }

    private static string Cell(string text) => text.ReplaceLineEndings(" ").Replace("|", "\\|");
    private static string Label(string text) => text.ReplaceLineEndings(" ").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string Fence(string text, int min) =>
        new('`', Math.Max(min, Regex.Matches(text, "`+").Select(m => m.Length + 1).DefaultIfEmpty().Max()));
    private static string Code(string text)
    {
        var fence = Fence(text, 1);
        return fence + text + fence;
    }
}
