using System.Text;
using System.Text.Json;

namespace SchemaQuill;

internal sealed class JsonSource(string text, string? source)
{
    private readonly Dictionary<string, SourceSpan> locations = new();
    private int byteOffset, offset, lineNumber, lineStart;

    private readonly byte[] bytes = Encoding.UTF8.GetBytes(text);
    private static readonly JsonSerializerOptions Formatting = new()
    {
        WriteIndented = true,
        IndentSize = 4,
        NewLine = "\n"
    };

    public IReadOnlyDictionary<string, SourceSpan> Index()
    {
        var reader = new Utf8JsonReader(bytes);
        reader.Read();
        Visit(ref reader, "");
        return locations;
    }

    private void Advance(int nextByte)
    {
        int next = offset + Encoding.UTF8.GetCharCount(bytes.AsSpan(byteOffset, nextByte - byteOffset));
        for (; offset < next; offset++)
        {
            if (text[offset] != '\n') continue;
            lineNumber++;
            lineStart = offset + 1;
        }
        byteOffset = nextByte;
    }

    private void Visit(ref Utf8JsonReader reader, string path)
    {
        int firstByte = (int)reader.TokenStartIndex;
        Advance(firstByte);
        int start = offset;
        var kind = SourceNodeKind.JsonValue;
        // Keep insertion order by value start for conversion error lookup.
        var location = locations[path] = Span(path, lineNumber, lineStart, start);
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            kind = SourceNodeKind.JsonArray;
            int index = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                Visit(ref reader, $"{path}/{index++}");
        }
        else if (reader.TokenType == JsonTokenType.StartObject)
        {
            kind = SourceNodeKind.JsonObject;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var member = Child(path, reader.GetString()!);
                reader.Read();
                Visit(ref reader, member);
            }
        }
        Advance((int)reader.BytesConsumed);
        var raw = bytes.AsMemory(firstByte, byteOffset - firstByte);
        locations[path] = location.WithExcerpts(text.AsSpan(start, offset - start), () => Normalize(raw)) with
        {
            NodeKind = kind,
            EndLine = lineNumber + 1,
            EndColumn = offset - lineStart + 1
        };
    }

    private static string Normalize(ReadOnlyMemory<byte> raw)
    {
        using var value = JsonDocument.Parse(raw);
        return JsonSerializer.Serialize(value, Formatting);
    }

    public static string Child(string path, string name) =>
        path + "/" + name.Replace("~", "~0").Replace("/", "~1");

    public SourceSpan ConversionError(JsonException error)
    {
        var end = Error(error);
        try
        {
            return Index().Values.LastOrDefault(s => s.Line < end.Line ||
                s.Line == end.Line && s.Column <= end.Column) ?? end;
        }
        catch (JsonException)
        {
            return end;
        }
    }

    public SourceSpan Error(JsonException error)
    {
        int line = (int)(error.LineNumber ?? 0);
        int start = 0;
        for (int i = 0; i < line; i++) start = text.IndexOf('\n', start) + 1;
        var end = text.IndexOf('\n', start);
        var bytes = Encoding.UTF8.GetBytes(text[start..(end < 0 ? text.Length : end)]);
        var column = Encoding.UTF8.GetCharCount(bytes, 0, (int)Math.Min(bytes.Length, error.BytePositionInLine ?? 0));
        return Span(error.Path ?? "", line, start, start + column);
    }

    private SourceSpan Span(string path, int line, int start, int position)
    {
        var from = Math.Max(start, position - 60);
        var excerpt = SourceSpan.Context(text, from, Math.Min(from + 160, text.Length)).Split('\n')[0].TrimEnd('\r');
        return new(path, line + 1, position - start + 1, excerpt, source);
    }
}
