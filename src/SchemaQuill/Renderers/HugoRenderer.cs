using System.Text;
using System.Text.Json;

namespace SchemaQuill;

/// <summary>Optional page metadata written to Hugo front matter.</summary>
public sealed record HugoOptions(string? Title = null, string? Description = null, int? Weight = null);

/// <summary>Produces Markdown with Hugo front matter.</summary>
public sealed class HugoRenderer(HugoOptions? options = null) : IDocumentationRenderer
{
    /// <summary>Renders the page with a single title in the front matter.</summary>
    public Result<string> Render(ReferenceDocument document)
    {
        var builder = new StringBuilder("---\n");
        builder.Append("title: ").Append(JsonSerializer.Serialize(options?.Title ?? document.Title)).Append('\n');
        if (options?.Description is { } description)
            builder.Append("description: ").Append(JsonSerializer.Serialize(description)).Append('\n');
        if (options?.Weight is { } weight)
            builder.Append("weight: ").Append(weight).Append('\n');
        builder.Append("---\n\n").Append(MarkdownRenderer.Format(document, includeTitle: false));
        return Result<string>.Ok(builder.ToString());
    }
}
