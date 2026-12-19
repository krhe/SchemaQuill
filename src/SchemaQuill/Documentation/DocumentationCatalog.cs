using System.Reflection;
using Markdig;
using Markdig.Syntax;

namespace SchemaQuill;

/// <summary>Supplies inline Markdown and optionally defines a reusable name.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Enum | AttributeTargets.Field)]
public sealed class DocumentationAttribute(string markdown) : Attribute
{
    /// <summary>Defines named Markdown for references within the current model.</summary>
    public DocumentationAttribute(string id, string markdown) : this(markdown) => Id = id;

    /// <summary>The reusable definition name, if supplied.</summary>
    public string? Id { get; }
    /// <summary>Full Markdown content.</summary>
    public string Markdown { get; } = markdown;
}

/// <summary>Overrides the automatic summary without replacing detailed prose.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Enum | AttributeTargets.Field)]
public sealed class SummaryAttribute(string text) : Attribute
{
    /// <summary>Markdown to use in summaries.</summary>
    public string Text { get; } = text;
}

/// <summary>Reuses a named documentation definition from this model.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Enum | AttributeTargets.Field)]
public sealed class DocumentationReferenceAttribute(string id) : Attribute
{
    /// <summary>Name of the referenced definition.</summary>
    public string Id { get; } = id;
}

/// <summary>Loads Markdown relative to the configured documentation directory.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Enum | AttributeTargets.Field)]
public sealed class DocumentationFileAttribute(string path) : Attribute
{
    /// <summary>Relative Markdown file path.</summary>
    public string Path { get; } = path;
}

/// <summary>Loads Markdown from a manifest resource in the declaring assembly.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Enum | AttributeTargets.Field)]
public sealed class DocumentationResourceAttribute(string name) : Attribute
{
    /// <summary>Fully qualified resource name.</summary>
    public string Name { get; } = name;
}

/// <summary>Number of eligible entries and the entries without a description.</summary>
public sealed record DocumentationCoverage(int Total, IReadOnlyList<MemberInfo> Missing)
{
    /// <summary>Number of entries containing documentation.</summary>
    public int Documented => Total - Missing.Count;
    /// <summary>Documented share on a scale from zero to one hundred.</summary>
    public double Percentage => Total == 0 ? 100 : 100d * Documented / Total;
}

/// <summary>Documentation resolved for one model and generation run.</summary>
public sealed class DocumentationCatalog
{
    private readonly Dictionary<MemberInfo, string> sources;

    private DocumentationCatalog(Dictionary<MemberInfo, string> bodies, Dictionary<MemberInfo, string> sources,
        List<Diagnostic> diagnostics, DocumentationCoverage coverage)
    {
        Bodies = bodies.AsReadOnly();
        this.sources = sources;
        Summaries = SummariesFor(ReferenceView.Combined);
        Diagnostics = diagnostics.AsReadOnly();
        Coverage = coverage;
    }

    /// <summary>Detailed Markdown without the summary delimiter.</summary>
    public IReadOnlyDictionary<MemberInfo, string> Bodies { get; }
    /// <summary>Default summaries for the combined view.</summary>
    public IReadOnlyDictionary<MemberInfo, string> Summaries { get; }
    /// <summary>Resolution errors and missing documentation notices.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
    /// <summary>Coverage of the selected type graph.</summary>
    public DocumentationCoverage Coverage { get; }

    /// <summary>Extracts summaries after excluding prose and examples outside the selected view.</summary>
    public IReadOnlyDictionary<MemberInfo, string> SummariesFor(ReferenceView view, string? formatId = null,
        IEnumerable<IDataFormat>? registered = null)
    {
        return sources.ToDictionary(pair => pair.Key, pair =>
        {
            string Select(string raw) => ReferenceDocument.SelectText(raw, view, formatId, registered);
            if (pair.Key.GetCustomAttribute<SummaryAttribute>() is { } summary &&
                Select(summary.Text) is { Length: > 0 } text) return text;
            var parts = SplitIntroduction(Select(pair.Value));
            return parts.Length > 1 && parts[0].Length > 0 ? parts[0] :
                FirstParagraph(string.Join("\n\n", parts).Trim());
        }).AsReadOnly();
    }

    /// <summary>Resolves all sources and measures coverage, optionally limited to the specified formats.</summary>
    public static DocumentationCatalog Resolve(SchemaModel model, string? baseDirectory = null,
        bool requireComplete = true, IEnumerable<IDataFormat>? formats = null)
    {
        Dictionary<MemberInfo, string> bodies = [];
        Dictionary<MemberInfo, string> sources = [];
        List<Diagnostic> diagnostics = [];
        List<MemberInfo> missing = [];
        var all = model.Types.Values.SelectMany(Members).Distinct().ToArray();
        var members = Visible(model, formats, all);
        var definitions = Definitions(all, diagnostics);

        foreach (var member in members)
        {
            var summary = member.GetCustomAttribute<SummaryAttribute>()?.Text.Trim();
            var markdown = ReadSource(member, definitions, summary, baseDirectory, diagnostics);
            if (markdown == null)
            {
                missing.Add(member);
                continue;
            }
            var parts = SplitIntroduction(markdown);
            var body = string.Join("\n\n", parts.Where(p => p.Length != 0));
            if (body.Length == 0)
            {
                missing.Add(member);
                diagnostics.Add(new("SQ4001", "Missing documentation.",
                    requireComplete ? Severity.Error : Severity.Warning, Identity(member)));
                continue;
            }

            bodies[member] = body;
            sources[member] = markdown;
        }
        return new(bodies, sources, diagnostics, new(members.Length, missing.AsReadOnly()));
    }

    private static MemberInfo[] Visible(SchemaModel model, IEnumerable<IDataFormat>? formats, MemberInfo[] all)
    {
        var members = all;
        if (formats != null)
        {
            var visible = new HashSet<MemberInfo>();
            foreach (var format in formats)
                foreach (var type in ReferenceDocument.ReachableTypes(model, format))
                {
                    if (type.IsEnum) visible.UnionWith(Members(model.Types[type]));
                    visible.Add(type);
                    foreach (var member in model.Types[type].Members)
                        if (format.Map(model, member) != null) visible.Add(member.Property);
                }
            members = all.Where(visible.Contains).ToArray();
        }
        return members;
    }

    internal DocumentationCoverage CoverageFor(SchemaModel model, IEnumerable<IDataFormat> formats,
        ReferenceView view, string? formatId)
    {
        var selected = formats.Where(f => ReferenceDocument.Includes(view, f.Id, formatId));
        var all = model.Types.Values.SelectMany(Members).Distinct().ToArray();
        var visible = Visible(model, view == ReferenceView.Model ? null : selected, all);
        var summaries = SummariesFor(view, formatId, formats);
        var missing = visible.Where(m => string.IsNullOrWhiteSpace(summaries.GetValueOrDefault(m)) &&
            string.IsNullOrWhiteSpace(ReferenceDocument.SelectText(Bodies.GetValueOrDefault(m, ""), view, formatId, formats)));
        return new(visible.Length, missing.ToList().AsReadOnly());
    }

    internal static string MemberName(MemberInfo member) => Identity(member);

    private static Dictionary<string, string?> Definitions(MemberInfo[] members, List<Diagnostic> diagnostics)
    {
        var definitions = new Dictionary<string, string?>(StringComparer.Ordinal);
        var groups = members.Select(m => (Member: m, Doc: m.GetCustomAttribute<DocumentationAttribute>()))
            .Where(item => item.Doc?.Id != null).GroupBy(item => item.Doc!.Id!, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var texts = group.Select(item => item.Doc!.Markdown).Distinct().ToArray();
            definitions[group.Key] = texts.Length == 1 ? texts[0] : null;
            if (texts.Length > 1)
            {
                var sources = string.Join(", ", group.Select(item => Identity(item.Member)).Order(StringComparer.Ordinal));
                diagnostics.Add(new("SQ4003", $"Conflicting definitions for '{group.Key}' in {sources}."));
            }
        }
        return definitions;
    }

    private static string? ReadSource(MemberInfo member, Dictionary<string, string?> definitions,
        string? summary, string? baseDirectory, List<Diagnostic> diagnostics)
    {
        var inline = member.GetCustomAttribute<DocumentationAttribute>();
        var reference = member.GetCustomAttribute<DocumentationReferenceAttribute>();
        var file = member.GetCustomAttribute<DocumentationFileAttribute>();
        var resource = member.GetCustomAttribute<DocumentationResourceAttribute>();
        Attribute?[] sources = [inline, reference, file, resource];
        if (sources.Count(source => source != null) > 1)
        {
            diagnostics.Add(new("SQ4006", "Specify one documentation source.", Member: Identity(member)));
            return null;
        }

        if (reference != null)
        {
            if (!string.IsNullOrWhiteSpace(reference.Id) && definitions.TryGetValue(reference.Id, out var text))
                return text;
            diagnostics.Add(new("SQ4002", $"Undefined documentation ID '{reference.Id}'.", Member: Identity(member)));
            return null;
        }

        try
        {
            if (file != null) return ReadFile(baseDirectory, file.Path);
            if (resource == null) return inline?.Markdown ?? summary ?? "";

            using var stream = member.Module.Assembly.GetManifestResourceStream(resource.Name);
            if (stream == null)
            {
                diagnostics.Add(new("SQ4005", $"Missing resource '{resource.Name}'.", Member: Identity(member)));
                return null;
            }
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            diagnostics.Add(new("SQ4004", $"Cannot read '{file?.Path ?? resource?.Name}'. {ex.Message}", Member: Identity(member)));
            return null;
        }
    }

    private static string ReadFile(string? baseDirectory, string path)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory) || Path.IsPathRooted(path))
            throw new IOException("Specify a relative file name and an explicit base directory.");

        var root = Path.GetFullPath(baseDirectory);
        var relative = Path.GetRelativePath(root, Path.GetFullPath(path, root));
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException("Documentation must stay inside the base directory.");

        var current = root;
        foreach (var component in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, component);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Documentation paths cannot follow symbolic links.");
        }
        return File.ReadAllText(current);
    }

    private static string Identity(MemberInfo member) =>
        member is Type ? member.Name : $"{member.DeclaringType!.Name}.{member.Name}";

    private static IEnumerable<MemberInfo> Members(SchemaType type)
    {
        yield return type.Type;
        foreach (var member in type.Members) yield return member.Property;
        if (type.Type.IsEnum)
            foreach (var field in type.Type.GetFields(BindingFlags.Public | BindingFlags.Static))
                yield return field;
    }

    private static string[] SplitIntroduction(string markdown)
    {
        const string marker = "<!-- DETAILED -->";
        int index = markdown.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0) return [markdown.Trim()];
        var code = Markdown.Parse(markdown).Descendants()
            .Where(node => node is CodeBlock or Markdig.Syntax.Inlines.CodeInline)
            .Select(node => node.Span).ToArray();
        while (index >= 0)
        {
            if (!code.Any(span => span.Start <= index && index <= span.End))
                return [markdown[..index].Trim(), markdown[(index + marker.Length)..].Trim()];
            index = markdown.IndexOf(marker, index + marker.Length, StringComparison.Ordinal);
        }
        return [markdown.Trim()];
    }

    private static string FirstParagraph(string body)
    {
        var paragraph = Markdown.Parse(body).OfType<ParagraphBlock>().FirstOrDefault();
        return paragraph is null ? body : body[paragraph.Span.Start..(paragraph.Span.End + 1)];
    }
}
