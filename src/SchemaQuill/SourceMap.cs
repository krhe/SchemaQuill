using System.Runtime.CompilerServices;
using System.Text;

namespace SchemaQuill;

/// <summary>Identifies the construct covered by a source range.</summary>
public enum SourceNodeKind
{
    /// <summary>No construct was identified.</summary>
    Unknown,
    /// <summary>An XML element including its markup.</summary>
    XmlElement,
    /// <summary>An XML attribute including its name and quoted value.</summary>
    XmlAttribute,
    /// <summary>A JSON object.</summary>
    JsonObject,
    /// <summary>A JSON array.</summary>
    JsonArray,
    /// <summary>A JSON string, number, boolean or null.</summary>
    JsonValue
}

/// <summary>One-based source location. Columns count UTF-16 code units. Unknown coordinates are null.</summary>
/// <param name="Path">The format-specific path, such as a JSON Pointer.</param>
/// <param name="Line">The line containing the diagnostic position.</param>
/// <param name="Column">The diagnostic column, at the element name for XML elements.</param>
/// <param name="Excerpt">A bounded line of context around the diagnostic position.</param>
/// <param name="Source">The caller's optional source identifier.</param>
public sealed record SourceSpan(string Path, int? Line, int? Column, string? Excerpt, string? Source = null)
{
    /// <summary>Gets the construct covered by the range.</summary>
    public SourceNodeKind NodeKind { get; init; }

    /// <summary>Gets the inclusive starting line.</summary>
    public int? StartLine => Line;

    /// <summary>Gets the inclusive starting column, at the opening angle bracket for XML elements.</summary>
    public int? StartColumn => NodeKind == SourceNodeKind.XmlElement ? Column - 1 : Column;

    /// <summary>Gets the end-exclusive line, if the full range is known.</summary>
    public int? EndLine { get; init; }

    /// <summary>Gets the end-exclusive column, if the full range is known.</summary>
    public int? EndColumn { get; init; }

    /// <summary>Gets exact source text, with the middle omitted above 16 KiB of UTF-8.</summary>
    public string? RawExcerpt { get; private init; }

    /// <summary>Gets a formatted representation with the middle omitted above 16 KiB of UTF-8.</summary>
    public string? NormalizedExcerpt => Formatted?.Value.Text;

    /// <summary>Indicates whether the raw or normalized excerpt omits text.</summary>
    public bool IsTruncated => RawTruncated || Formatted?.Value.Truncated == true;

    private bool RawTruncated { get; init; }
    private Lazy<(string Text, bool Truncated)>? Formatted { get; init; }

    internal static string Context(string text, int start, int end)
    {
        if (start < end && char.IsLowSurrogate(text[start])) start++;
        if (start < end && char.IsHighSurrogate(text[end - 1])) end--;
        return text[start..end];
    }

    internal SourceSpan WithExcerpts(ReadOnlySpan<char> raw, Func<string> normalize)
    {
        var original = Bound(raw);
        return this with
        {
            RawExcerpt = original.Text,
            RawTruncated = original.Truncated,
            // Avoid serializing overlapping subtrees while building the source index.
            Formatted = new(() => Bound(normalize()))
        };
    }

    private static (string Text, bool Truncated) Bound(ReadOnlySpan<char> text)
    {
        const int limit = 16 * 1024;
        const string marker = "\n... source omitted ...\n";
        if (text.Length <= limit && Encoding.UTF8.GetByteCount(text) <= limit) return (text.ToString(), false);

        int remaining = limit - marker.Length;
        int start = 0, end = text.Length;
        foreach (var rune in text.EnumerateRunes())
        {
            if (remaining - rune.Utf8SequenceLength < (limit - marker.Length) / 2) break;
            remaining -= rune.Utf8SequenceLength;
            start += rune.Utf16SequenceLength;
        }
        while (end > start)
        {
            Rune.DecodeLastFromUtf16(text[..end], out var rune, out int consumed);
            if (remaining < rune.Utf8SequenceLength) break;
            remaining -= rune.Utf8SequenceLength;
            end -= consumed;
        }
        return (string.Concat(text[..start], marker, text[end..]), true);
    }
}

/// <summary>Indicates whether one source node identifies a particular object.</summary>
public enum SourceCorrelationStatus
{
    /// <summary>No object span was recorded.</summary>
    NotTracked,
    /// <summary>A single source node identifies the instance.</summary>
    Correlated,
    /// <summary>Multiple source nodes correspond to the same instance.</summary>
    CorrelationUnavailable
}

/// <summary>Looks up original source locations by object identity without keeping the objects alive.</summary>
public sealed class SourceMap
{
    private sealed class Entry
    {
        public Dictionary<string, List<SourceSpan>>? Members { get; set; } = new(StringComparer.Ordinal);
    }

    private readonly ConditionalWeakTable<object, Entry> entries = new();

    internal static bool PreservesOrder(object collection)
    {
        var type = collection.GetType();
        return type.IsArray || type.IsGenericType &&
            (type.GetGenericTypeDefinition() == typeof(List<>) ||
             type.GetGenericTypeDefinition() == typeof(System.Collections.ObjectModel.Collection<>));
    }

    internal void MarkUnavailable(object instance)
    {
        var entry = entries.GetOrCreateValue(instance);
        if (entry.Members is not { } members) return;
        foreach (var list in members.Values) list.Clear();
        entry.Members = null;
    }

    /// <summary>
    /// Records a property occurrence, or the object's own span when <paramref name="property"/> is null.
    /// A second object occurrence invalidates all locations for that instance.
    /// </summary>
    public void Add(object instance, string? property, SourceSpan span)
    {
        var entry = entries.GetOrCreateValue(instance);
        if (entry.Members is not { } members) return;
        if (property is null && members.ContainsKey(""))
        {
            MarkUnavailable(instance);
            return;
        }
        if (!members.TryGetValue(property ?? "", out var spans))
            members[property ?? ""] = spans = [];
        spans.Add(span);
    }

    /// <summary>Returns the status of the object's own span, independently of property occurrences.</summary>
    public SourceCorrelationStatus GetCorrelationStatus(object instance)
    {
        if (!entries.TryGetValue(instance, out var entry)) return SourceCorrelationStatus.NotTracked;
        if (entry.Members is null) return SourceCorrelationStatus.CorrelationUnavailable;
        return entry.Members.ContainsKey("") ? SourceCorrelationStatus.Correlated : SourceCorrelationStatus.NotTracked;
    }

    /// <summary>
    /// Returns occurrences of a CLR property, or the object's own span if the name is omitted.
    /// Missing and ambiguous locations return an empty list.
    /// </summary>
    public IReadOnlyList<SourceSpan> Find(object instance, string? property = null) =>
        entries.TryGetValue(instance, out var entry) && entry.Members is { } members &&
        members.TryGetValue(property ?? "", out var spans)
            ? spans.AsReadOnly() : [];
}

/// <summary>Correlates a deserialized object graph with its original document.</summary>
public interface ISourceLocator
{
    /// <summary>Builds a source map, optionally labeling its spans with a caller-supplied source name.</summary>
    SourceMap Locate(SchemaModel model, string document, object value, string? source = null);
}
