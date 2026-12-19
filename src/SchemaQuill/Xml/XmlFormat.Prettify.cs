using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SchemaQuill;

public sealed partial class XmlFormat
{
    private const string Indentation = "    ";

    /// <summary>Formats an XML document with four-space indentation and LF line endings.</summary>
    /// <remarks>
    /// Places attributes on separate lines, aligns comments and ends with a newline.
    /// An existing XML declaration specifies UTF-8 in the result.
    /// Malformed XML, DTDs and inputs exceeding the parser limits produce diagnostic SQ2003.
    /// </remarks>
    public Result<string> Prettify(string document)
    {
        try
        {
            return Result<string>.Ok(FormatDocument(Parse(document)));
        }
        catch (XmlException ex)
        {
            var location = new XmlSource(document, null).Span(ex.LineNumber, ex.LinePosition);
            return Result<string>.Fail(new Diagnostic("SQ2003", ex.Message, Location: location));
        }
    }

    private static string FormatDocument(XDocument input)
    {
        input.Nodes().OfType<XText>().Remove();
        foreach (var element in input.Descendants())
        {
            if (element.Nodes().All(n => n is XText)) continue;
            var text = element.Nodes().OfType<XText>();
            // The reader normalizes literal line endings. A remaining CR came from a character reference.
            if (text.Any(t => t is XCData || t.Value.AsSpan().ContainsAnyExcept(' ', '\t', '\n')) ||
                element.AncestorsAndSelf().Attributes(XNamespace.Xml + "space").FirstOrDefault()?.Value == "preserve")
            {
                // Signal mixed content before XmlWriter indents the first inline node.
                if (element.FirstNode is not (null or XText)) element.AddFirst(new XText(""));
            }
            else
                text.Remove();
        }

        foreach (var comment in input.DescendantNodes().OfType<XComment>())
            comment.Value = FormatComment(comment);

        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            OmitXmlDeclaration = input.Declaration == null,
            Indent = true,
            IndentChars = Indentation,
            NewLineHandling = NewLineHandling.Entitize,
            NewLineChars = "\n",
            NewLineOnAttributes = true
        }))
            input.Save(writer);
        output.WriteByte((byte)'\n');
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }

    private static string FormatComment(XComment comment)
    {
        var value = comment.Value.Trim();
        if (value.Length == 0) return "";
        if (!value.Contains('\n')) return $" {value} ";

        var indent = new string(' ', comment.Ancestors().Count() * Indentation.Length);
        var lines = value.Split('\n', StringSplitOptions.TrimEntries);
        var body = string.Join("\n", lines.Select(line => line.Length == 0 ? "" : indent + Indentation + line));
        return $"\n{body}\n{indent}";
    }
}
