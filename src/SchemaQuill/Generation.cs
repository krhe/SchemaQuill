namespace SchemaQuill;

/// <summary>Provides generation and analysis for annotated roots.</summary>
public static partial class SchemaQuill
{
    /// <summary>Starts an independent generation job with optional model conventions.</summary>
    public static GenerationJob<T> For<T>(SchemaOptions? options = null) => new(options ?? new());
}

/// <summary>The in-memory artifacts, diagnostics and coverage of one job.</summary>
public sealed class GenerationResult
{
    internal GenerationResult(IReadOnlyDictionary<string, string> artifacts, IReadOnlyList<Diagnostic> diagnostics,
        DocumentationCoverage? coverage)
    {
        Artifacts = artifacts;
        Diagnostics = diagnostics;
        Coverage = coverage;
    }

    /// <summary>Generated text by relative path. Check success before using partial results.</summary>
    public IReadOnlyDictionary<string, string> Artifacts { get; }
    /// <summary>All reported issues, including coverage and example diagnostics.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
    /// <summary>Documentation measurements, or null when the job failed before resolution.</summary>
    public DocumentationCoverage? Coverage { get; }
    /// <summary>Whether the job reported any errors.</summary>
    public bool Failed => Diagnostics.Any(d => d.Severity == Severity.Error);
    /// <summary>Whether the artifacts passed the requested checks.</summary>
    public bool Success => !Failed;

    /// <summary>Checks all destinations before writing the successful result under the requested directory. Existing files are replaced.</summary>
    public void WriteTo(string directory)
    {
        ThrowIfFailed();
        var root = Path.GetFullPath(directory);
        var destinations = Artifacts.Select(f => (Path: Destination(root, f.Key), f.Value)).ToArray();
        foreach (var (destination, content) in destinations)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination, content);
        }
    }

    private static string Destination(string root, string name)
    {
        var path = root;
        var parts = name.Split('/', '\\');
        for (int i = 0; i < parts.Length; i++)
        {
            path = Path.Combine(path, parts[i]);
            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            bool file = i == parts.Length - 1;
            if (attributes.HasFlag(FileAttributes.ReparsePoint) ||
                attributes.HasFlag(FileAttributes.Directory) == file ||
                (file && attributes.HasFlag(FileAttributes.ReadOnly)))
                throw new IOException($"Cannot write artifact '{name}' through '{path}'.");
        }
        return path;
    }

    /// <summary>Throws SchemaQuillException when generation reported errors.</summary>
    public void ThrowIfFailed()
    {
        if (Failed) throw new SchemaQuillException(Diagnostics);
    }
}

/// <summary>Builds a set of schema and documentation requests for one root type.</summary>
public sealed class GenerationJob<T>
{
    private readonly SchemaOptions options;
    private readonly List<(string Format, string Path)> schemas = [];
    private readonly List<(string Title, T Value)> examples = [];
    private bool requireComplete = true;
    private bool reportCoverage;
    private string? baseDirectory;
    private readonly List<(string Path, IDocumentationRenderer Renderer, ReferenceView View, string? FormatId)> documents = [];
    private readonly List<IDataFormat> formats = [new XmlFormat(), new JsonFormat()];

    internal GenerationJob(SchemaOptions options) => this.options = options;

    /// <summary>Appends counts and missing member names for each requested reference view.</summary>
    public GenerationJob<T> WithCoverageReport()
    {
        reportCoverage = true;
        return this;
    }

    /// <summary>Specifies the root for relative Markdown file sources.</summary>
    public GenerationJob<T> WithDocumentationDirectory(string directory)
    {
        baseDirectory = Path.GetFullPath(directory);
        return this;
    }

    /// <summary>Uses a renderer for a built-in view at the supplied relative path.</summary>
    public GenerationJob<T> GenerateDocumentation(string path, IDocumentationRenderer renderer,
        ReferenceView view = ReferenceView.Combined)
    {
        documents.Add((path, renderer, view, null));
        return this;
    }

    /// <summary>Requests a reference for one registered provider, including a third-party format.</summary>
    public GenerationJob<T> GenerateDocumentation(string path, IDocumentationRenderer renderer, string formatId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formatId);
        documents.Add((path, renderer, ReferenceView.Combined, formatId));
        return this;
    }

    /// <summary>Requests a standalone XML Schema.</summary>
    public GenerationJob<T> GenerateXsd(string path) => GenerateSchema("xml", path);
    /// <summary>Requests a Markdown reference.</summary>
    public GenerationJob<T> GenerateMarkdown(string path, ReferenceView view = ReferenceView.Combined) =>
        GenerateDocumentation(path, new MarkdownRenderer(), view);
    /// <summary>Requests a standalone HTML reference.</summary>
    public GenerationJob<T> GenerateHtml(string path, ReferenceView view = ReferenceView.Combined) =>
        GenerateDocumentation(path, new HtmlRenderer(), view);
    /// <summary>Requests a LaTeX source document.</summary>
    public GenerationJob<T> GenerateLatex(string path, ReferenceView view = ReferenceView.Combined) =>
        GenerateDocumentation(path, new LatexRenderer(), view);
    /// <summary>Requests Hugo Markdown with optional page metadata.</summary>
    public GenerationJob<T> GenerateHugo(string path, ReferenceView view = ReferenceView.Combined, HugoOptions? options = null) =>
        GenerateDocumentation(path, new HugoRenderer(options), view);
    /// <summary>Requests a Draft 2020-12 JSON Schema.</summary>
    public GenerationJob<T> GenerateJsonSchema(string path) => GenerateSchema("json", path);

    /// <summary>Requests a schema from a registered provider by identifier.</summary>
    public GenerationJob<T> GenerateSchema(string format, string path)
    {
        schemas.Add((format, path));
        return this;
    }

    /// <summary>Controls whether missing descriptions fail generation. Enabled by default.</summary>
    public GenerationJob<T> RequireCompleteDocumentation(bool enabled)
    {
        requireComplete = enabled;
        return this;
    }

    /// <summary>Registers another data provider with a unique identifier.</summary>
    public GenerationJob<T> AddDataFormat(IDataFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentException.ThrowIfNullOrWhiteSpace(format.Id);
        if (formats.Any(f => f.Id == format.Id))
            throw new ArgumentException($"Format '{format.Id}' already registered.", nameof(format));
        formats.Add(format);
        return this;
    }

    /// <summary>Adds an example to serialize and validate against each configured provider.</summary>
    public GenerationJob<T> WithExample(string title, T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        examples.Add((title, value));
        return this;
    }

    private List<Diagnostic> CheckPaths()
    {
        List<Diagnostic> issues = [];
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        foreach (var path in schemas.Select(s => s.Path).Concat(documents.Select(d => d.Path)))
        {
            var parts = path.Split('/', '\\');
            if (parts.Any(p => string.IsNullOrWhiteSpace(p) || p is "." or ".." || p.Contains(':') ||
                p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || p.EndsWith('.') || p.EndsWith(' ')))
                issues.Add(new("SQ501", $"Use a valid relative artifact path: '{path}'."));
            else if (!paths.Add(string.Join('/', parts)))
                issues.Add(new("SQ502", $"Duplicate artifact path '{path}'."));
        }
        foreach (var path in paths)
        {
            for (int i = path.IndexOf('/'); i >= 0; i = path.IndexOf('/', i + 1))
                if (paths.Contains(path[..i]))
                    issues.Add(new("SQ504", $"'{path[..i]}' cannot be both an output file and a directory."));
        }
        return issues;
    }

    /// <summary>Builds all requested artifacts and diagnostics without writing to disk.</summary>
    public GenerationResult Run()
    {
        Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
        var issues = CheckPaths();
        if (issues.Count > 0) return new(files.AsReadOnly(), issues.AsReadOnly(), null);
        var analysis = SchemaQuill.Analyze<T>(options);
        if (analysis.Failed) return new(files.AsReadOnly(), analysis.Diagnostics, null);
        var model = analysis.Value;
        var selected = formats.Where(f => schemas.Any(s => s.Format == f.Id) ||
            documents.Any(d => ReferenceDocument.Includes(d.View, f.Id, d.FormatId))).ToArray();
        var fullModel = documents.Any(d => d.View == ReferenceView.Model) || selected.Length == 0;
        var docs = DocumentationCatalog.Resolve(model, baseDirectory, requireComplete, fullModel ? null : selected);
        issues.AddRange(docs.Diagnostics);
        var missing = docs.Coverage.Missing.ToList();
        var views = documents.Select(d => (d.View, d.FormatId))
            .Concat(schemas.Select(s => (ReferenceView.Combined, (string?)s.Format))).Distinct();
        var coverageByView = views.ToDictionary(v => v, v => docs.CoverageFor(model, formats, v.Item1, v.Item2));
        foreach (var ((view, id), coverage) in coverageByView)
        {
            foreach (var member in coverage.Missing.Except(missing).ToArray())
            {
                missing.Add(member);
                issues.Add(new("SQ4001", $"Missing documentation for {id ?? view.ToString()}.",
                    requireComplete ? Severity.Error : Severity.Warning, DocumentationCatalog.MemberName(member)));
            }
        }
        List<ReferenceExample> samples = [];
        HashSet<string> invalidFormats = [];
        var ids = schemas.Select(s => s.Format).Concat(documents.Select(d => d.FormatId).OfType<string>());
        foreach (var id in ids.Except(formats.Select(f => f.Id)))
            issues.Add(new("SQ503", $"Unregistered data format '{id}'."));
        foreach (var format in formats)
        {
            var requests = schemas.Where(s => s.Format == format.Id).ToArray();
            if (examples.Count == 0 && !selected.Contains(format)) continue;
            var result = format.GenerateSchema(model, docs.SummariesFor(ReferenceView.Combined, format.Id, formats));
            issues.AddRange(result.Diagnostics);
            if (result.Failed)
            {
                invalidFormats.Add(format.Id);
                continue;
            }
            foreach (var request in requests) files.Add(request.Path, result.Value);
            foreach (var (title, value) in examples)
            {
                Diagnostic Context(Diagnostic d) => d with { Message = $"{title} ({format.Id}): {d.Message}" };
                var text = format.SerializeExample(model, value!);
                issues.AddRange(text.Diagnostics.Select(Context));
                if (text.Failed) continue;
                var validation = format.Validate(text.Value, result.Value, title);
                issues.AddRange(validation.Diagnostics.Select(Context));
                if (validation.Success) samples.Add(new(title, format.Id, text.Value));
            }
        }
        foreach (var (path, renderer, view, id) in documents)
        {
            if (id != null && !formats.Any(f => f.Id == id)) continue;
            if (invalidFormats.Any(f => ReferenceDocument.Includes(view, f, id))) continue;
            var reference = ReferenceDocument.Create(model, docs, view, formats, samples, id);
            if (reportCoverage) reference = reference with { Coverage = coverageByView[(view, id)] };
            var result = renderer.Render(reference);
            issues.AddRange(result.Diagnostics);
            if (result.Success) files.Add(path, result.Value);
        }
        return new(files.AsReadOnly(), issues.AsReadOnly(), new(docs.Coverage.Total, missing.AsReadOnly()));
    }
}
