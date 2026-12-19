using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Net;

namespace SchemaQuill;

/// <summary>Produces a standalone HTML page with built-in styles and navigation.</summary>
public sealed class HtmlRenderer : IDocumentationRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables().UseAutoIdentifiers(AutoIdentifierOptions.GitHub).DisableHtml().Build();

    /// <summary>Renders a complete HTML document, escaping raw HTML in Markdown.</summary>
    public Result<string> Render(ReferenceDocument document)
    {
        var title = WebUtility.HtmlEncode(document.Title);
        var links = string.Join("\n", document.Types.Select(t =>
            $"<a href=\"#{WebUtility.HtmlEncode(t.Anchor)}\">{WebUtility.HtmlEncode(t.Name)}</a>"));
        var parsed = Markdown.Parse(MarkdownRenderer.Format(document, includeTitle: false), Pipeline);
        // The table delimiter must be escaped in Markdown. Markdig retains that escape in code spans.
        foreach (var code in parsed.Descendants<Table>().SelectMany(table => table.Descendants<CodeInline>()))
            code.Content = code.Content.Replace(@"\|", "|");
        var content = parsed.ToHtml(Pipeline);
        return Result<string>.Ok($$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>{{title}} · SchemaQuill</title>
              <style>
                * { box-sizing: border-box }
                body { margin: 0; color: #183240; font: 16px/1.6 system-ui, sans-serif; background: #f7faf9 }
                main { margin: auto; max-width: 72rem; padding: 3rem clamp(1rem, 4vw, 3rem) 6rem }
                nav { display:flex; gap: 1.2rem; flex-wrap:wrap; padding: .8rem 0 }
                header { border-bottom: 2px solid #197262 }
                header span { font-size: .8rem; letter-spacing: .12em; font-weight: 700; color:#166756; text-transform: uppercase }
                h1, h2, h3 { line-height: 1.2; overflow-wrap: anywhere }
                h1 { font-size: 2.6rem; margin: .4rem 0 }
                h2 { margin: 2.5rem 0 .75rem; scroll-margin: 1rem }
                h2:target { color: #197262 }
                a { color: #116454; text-underline-offset: .2em }
                table { border-collapse: collapse; width: 100%; background: white; font-size: .91rem }
                th, td { padding: .75rem; text-align: left; vertical-align: top; border-bottom: 1px solid #dde7e6 }
                th { background: #e6f0ed; font-size: .8rem }
                code { font: .9em/1.6 ui-monospace, Consolas, monospace; color: #85451f }
                pre { padding: 1.2rem; border-radius: .4rem; overflow-x: auto; background:#152e3b }
                pre code { color: #f0fff9 }
                @media (max-width: 52rem) { table {display: block; overflow-x: auto} }
              </style>
            </head>
            <body>
            <main>
            <header><span>SchemaQuill · {{WebUtility.HtmlEncode(document.FormatId ?? document.View.ToString())}} reference</span>
            <h1>{{title}}</h1>
            <nav aria-label="Types">{{links}}</nav></header>
            {{content}}
            </main>
            </body>
            </html>
            """.ReplaceLineEndings("\n"));
    }
}
