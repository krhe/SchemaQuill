using Markdig;
using Markdig.Syntax;
using System.Reflection;

namespace SchemaQuill;

/// <summary>Selects the data mappings and examples in a reference.</summary>
public enum ReferenceView
{
    /// <summary>All registered providers.</summary>
    Combined,
    /// <summary>Only XML.</summary>
    Xml,
    /// <summary>Only JSON.</summary>
    Json,
    /// <summary>Shared model without wire representations or executable examples.</summary>
    Model,
}

/// <summary>Renders the selected model, prose, mappings and examples.</summary>
public interface IDocumentationRenderer
{
    /// <summary>Produces one in-memory reference document.</summary>
    Result<string> Render(ReferenceDocument document);
}

/// <summary>A serialized example with its title and provider identifier.</summary>
public sealed record ReferenceExample(string Title, string Format, string Text);
/// <summary>A reference to a type definition within the document.</summary>
public sealed record ReferenceLink(string Label, string Anchor);
/// <summary>A property or enum value with its constraints, prose and selected mappings.</summary>
public sealed record ReferenceMember(string Name, string TypeName, string Usage, string Summary, string Body,
    IReadOnlyDictionary<string, string> Mappings, IReadOnlyList<ReferenceLink> Links);
/// <summary>A named type section and its document-local anchor.</summary>
public sealed record ReferenceType(string Name, string Anchor, string Body, IReadOnlyList<ReferenceMember> Members);
/// <summary>Renderer input containing the selected type sections and examples.</summary>
public sealed record ReferenceDocument(string Title, ReferenceView View, IReadOnlyList<ReferenceType> Types,
    IReadOnlyList<ReferenceExample> Examples)
{
    /// <summary>Identifier of the single selected provider, or null for a combined or model view.</summary>
    public string? FormatId { get; init; }

    /// <summary>Statistics and missing entries when the job requests a coverage report.</summary>
    public DocumentationCoverage? Coverage { get; init; }

    /// <summary>Document root names keyed by data format. Unnamed roots are omitted.</summary>
    public IReadOnlyDictionary<string, string> RootMappings { get; init; } = new Dictionary<string, string>().AsReadOnly();

    internal static bool Includes(ReferenceView view, string format, string? formatId = null) =>
        formatId != null ? format == formatId :
        view == ReferenceView.Combined || view == ReferenceView.Xml && format == "xml" ||
        view == ReferenceView.Json && format == "json";

    /// <summary>Builds renderer input for a view or a single registered provider.</summary>
    public static ReferenceDocument Create(SchemaModel model, DocumentationCatalog catalog,
        ReferenceView view, IEnumerable<IDataFormat> formats, IEnumerable<ReferenceExample> examples, string? formatId = null)
    {
        formatId ??= view switch { ReferenceView.Xml => "xml", ReferenceView.Json => "json", _ => null };
        var registered = formats.ToArray();
        var selected = registered.Where(f => Includes(view, f.Id, formatId)).ToArray();
        if (formatId != null && selected.Length == 0)
            throw new ArgumentException($"Unregistered data format '{formatId}'.", nameof(formatId));
        var reachable = selected.ToDictionary(f => f.Id, f => ReachableTypes(model, f));
        List<ReferenceType> types = [];
        var typeNames = new Dictionary<Type, string>();
        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        foreach (var type in model.Types.Keys)
        {
            string simple = type.Name.Split('`')[0];
            string name = simple;
            for (int index = 2; !used.Add(name); index++) name = $"{simple}-{index}";
            typeNames[type] = name;
        }
        string Anchor(Type type) => typeNames[type].ToLowerInvariant();
        var summaries = catalog.SummariesFor(view, formatId, registered);
        string Summary(MemberInfo member) => summaries.GetValueOrDefault(member, "");
        string Body(MemberInfo member) => SelectText(catalog.Bodies.GetValueOrDefault(member, ""), view, formatId, registered);
        foreach (var type in model.Types.Values)
        {
            var active = selected.Where(f => reachable[f.Id].Contains(type.Type)).ToArray();
            if (selected.Length > 0 && active.Length == 0) continue;
            List<ReferenceMember> members = [];
            if (type.Type.IsEnum)
                foreach (var field in type.Type.GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    var names = active.ToDictionary(f => f.Id, f => f.EnumName(field));
                    members.Add(new(field.Name, "enum", "value", Summary(field), Body(field), names, []));
                }
            foreach (var member in type.Members)
            {
                Dictionary<string, string> mappings = [];
                foreach (var format in active)
                {
                    if (format.Describe(model, member) is not { } name) continue;
                    mappings.Add(format.Id, name);
                }
                if (selected.Length > 0 && mappings.Count == 0) continue;
                var usage = (member.Required ? "required" : "optional") + (member.Nullable ? ", nullable" : "");
                var links = member.Choices.Select(c => new ReferenceLink(c.Name, Anchor(c.Type))).ToList();
                if (links.Count == 0 && typeNames.TryGetValue(member.ValueType, out var typeName))
                    links.Add(new(typeName, Anchor(member.ValueType)));
                if (member.IsCollection) usage += ", list";
                members.Add(new(member.Name, member.ValueType.Name + (member.IsCollection ? "[]" : ""), usage,
                    Summary(member.Property), Body(member.Property), mappings.AsReadOnly(), links.AsReadOnly()));
            }
            types.Add(new(typeNames[type.Type], Anchor(type.Type), Body(type.Type), members.AsReadOnly()));
        }
        var selectedExamples = examples.Where(e => selected.Any(f => f.Id == e.Format)).ToArray();
        var roots = new Dictionary<string, string>();
        foreach (var format in selected)
            if (format.RootName(model) is { } root) roots.Add(format.Id, root);
        return new($"{typeNames[model.Root]} reference", view, types.AsReadOnly(), selectedExamples)
        {
            FormatId = formatId,
            RootMappings = roots.AsReadOnly()
        };
    }

    internal static HashSet<Type> ReachableTypes(SchemaModel model, IDataFormat format)
    {
        HashSet<Type> visited = [];
        void Visit(Type type)
        {
            if (!model.Types.TryGetValue(type, out var definition) || !visited.Add(type)) return;
            foreach (var member in definition.Members)
            {
                if (format.Map(model, member) is null) continue;
                if (member.Choices.Count == 0) Visit(member.ValueType);
                foreach (var choice in member.Choices) Visit(choice.Type);
            }
        }
        Visit(model.Root);
        return visited;
    }

    internal static string SelectText(string markdown, ReferenceView view, string? formatId,
        IEnumerable<IDataFormat>? registered)
    {
        if (markdown.Length == 0) return markdown;
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        var fences = Markdown.Parse(markdown).Descendants<FencedCodeBlock>().ToDictionary(f => f.Line);
        List<string> selected = [];
        bool include = true;
        for (int i = 0; i < lines.Length; i++)
        {
            if (fences.TryGetValue(i, out var block))
            {
                var end = i + block.Lines.Count + (block.ClosingFencedCharCount > 0 ? 1 : 0);
                var language = registered?.FirstOrDefault(f =>
                    string.Equals(f.Id, block.Info, StringComparison.OrdinalIgnoreCase))?.Id;
                language ??= block.Info?.ToLowerInvariant() is "xml" or "json" ? block.Info.ToLowerInvariant() : null;
                if (include && (language == null || Includes(view, language, formatId)))
                    selected.AddRange(lines[i..Math.Min(end + 1, lines.Length)]);
                i = end;
                continue;
            }
            var line = lines[i].Trim();
            if (line.StartsWith("<!-- format:", StringComparison.Ordinal) && line.EndsWith("-->", StringComparison.Ordinal))
            {
                include = Includes(view, line[12..^3].Trim(), formatId);
            }
            else if (line == "<!-- /format -->") include = true;
            else if (include) selected.Add(lines[i]);
        }
        return string.Join('\n', selected).Trim();
    }
}
