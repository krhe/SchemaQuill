using System.Xml;
using System.Xml.Linq;

namespace SchemaQuill;

internal sealed class XmlSource(string document, string? source)
{
    private readonly Dictionary<XElement, string> paths = [];
    private readonly Dictionary<XObject, SourceSpan> locations = [];
    private int[]? offsets;
    private readonly Dictionary<int, int> elementEnds = [];

    private static IEnumerable<int> LineOffsets(string text)
    {
        yield return 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            if (text[i] is '\r' or '\n') yield return i + 1;
        }
    }

    private string Path(XElement? node)
    {
        if (node == null) return "/";
        if (node.Parent == null) return "/" + node.Name.LocalName;
        if (paths.TryGetValue(node, out var path)) return path;
        var prefix = Path(node.Parent);
        foreach (var group in node.Parent.Elements().GroupBy(child => child.Name))
        {
            var name = prefix + "/" + group.Key.LocalName;
            int index = 0;
            foreach (var element in group)
                paths[element] = group.Count() > 1 ? $"{name}[{++index}]" : name;
        }
        return paths[node];
    }

    public SourceSpan Span(XObject node)
    {
        if (locations.TryGetValue(node, out var cached)) return cached;
        var info = (IXmlLineInfo)node;
        var path = Path(node as XElement ?? node.Parent);
        if (node is XAttribute attribute) path += "/@" + attribute.Name.LocalName;
        var location = Span(info.LineNumber, info.LinePosition, path);
        if (!info.HasLineInfo() || node is not (XElement or XAttribute)) return location;
        int start = offsets![info.LineNumber - 1] + info.LinePosition - 1;
        int end;
        if (node is XElement)
        {
            if (elementEnds.Count == 0) IndexElements();
            start--;
            end = elementEnds[start];
        }
        else end = AttributeEnd(start);
        int line = Array.BinarySearch(offsets, end);
        if (line < 0) line = ~line - 1;
        return locations[node] = location.WithExcerpts(document.AsSpan(start, end - start), () => Normalize(node)) with
        {
            NodeKind = node is XElement ? SourceNodeKind.XmlElement : SourceNodeKind.XmlAttribute,
            EndLine = line + 1,
            EndColumn = end - offsets[line] + 1
        };
    }

    private static string Normalize(XObject node)
    {
        if (node is XAttribute attribute) return attribute.ToString();
        using var buffer = new StringWriter();
        using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            Indent = true,
            IndentChars = "    ",
            NewLineChars = "\n",
            NewLineOnAttributes = true
        }))
            FormatElement((XElement)node).WriteTo(writer);
        return buffer.ToString();
    }

    private static XElement FormatElement(XElement element)
    {
        var preserve = !element.HasElements || element.Nodes().OfType<XText>()
            .Any(t => t is XCData || !string.IsNullOrWhiteSpace(t.Value)) ||
            element.AncestorsAndSelf().Attributes(XNamespace.Xml + "space").FirstOrDefault()?.Value == "preserve";
        // Only nodes present before validation carry line information.
        return new XElement(element.Name,
            element.Attributes().Where(a => ((IXmlLineInfo)a).HasLineInfo()),
            element.Nodes().Where(n => ((IXmlLineInfo)n).HasLineInfo() && (preserve || n is not XText))
                .Select(n => n is XElement child ? FormatElement(child) : n));
    }

    private int AttributeEnd(int start)
    {
        int quote = document.AsSpan(start).IndexOfAny('"', '\'') + start;
        return document.IndexOf(document[quote], quote + 1) + 1;
    }

    // Schema validation may insert default attributes. Index the original markup instead.
    private void IndexElements()
    {
        using var reader = XmlReader.Create(new StringReader(document),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var info = (IXmlLineInfo)reader;
        Stack<int> starts = [];
        while (reader.Read())
        {
            if (reader.NodeType is not (XmlNodeType.Element or XmlNodeType.EndElement)) continue;
            int position = offsets![info.LineNumber - 1] + info.LinePosition - 1;
            if (reader.NodeType == XmlNodeType.Element)
            {
                starts.Push(position - 1);
                if (!reader.IsEmptyElement) continue;
                if (reader.HasAttributes)
                {
                    reader.MoveToAttribute(reader.AttributeCount - 1);
                    position = AttributeEnd(offsets[info.LineNumber - 1] + info.LinePosition - 1);
                    reader.MoveToElement();
                }
            }
            elementEnds[starts.Pop()] = document.IndexOf('>', position) + 1;
        }
    }

    public SourceSpan Span(int line, int column, string path = "/")
    {
        if (line < 1) return new(path, null, null, null, source);
        var lines = offsets ??= LineOffsets(document).ToArray();
        if (line > lines.Length) return new(path, null, null, null, source);
        int start = lines[line - 1];
        int end = line == lines.Length ? document.Length : lines[line];
        int left = Math.Clamp(start + column - 81, start, end);
        return new(path, line, column, SourceSpan.Context(document, left, Math.Min(end, left + 200)).TrimEnd(), source);
    }
}
