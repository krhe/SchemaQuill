namespace SchemaQuill;

/// <summary>Controls whether an issue prevents a successful result.</summary>
public enum Severity
{
    /// <summary>A nonfatal issue unless promoted by policy.</summary>
    Warning,
    /// <summary>An issue that prevents successful completion.</summary>
    Error,
}

/// <summary>Describes one issue, its stable code and any known model or input context.</summary>
public sealed record Diagnostic(string Code, string Message, Severity Severity = Severity.Error,
    string? Member = null, SourceSpan? Location = null, string? Expected = null,
    string? Actual = null, string? Suggestion = null)
{
    /// <summary>Formats a readable diagnostic with any available location, excerpt and suggestion.</summary>
    public override string ToString() =>
        $"{Severity} {Code}{(Member is null ? "" : $" [{Member}]")}: {Message}" +
        (Location is null ? "" : $" at {Location.Source}({Location.Line},{Location.Column}) {Location.Path}") +
        (Location?.Excerpt is { } excerpt ? Environment.NewLine + excerpt : "") +
        (Suggestion is null ? "" : Environment.NewLine + Suggestion);
}

/// <summary>Raised when a caller requests exception handling for a failed operation.</summary>
public sealed class SchemaQuillException(IReadOnlyList<Diagnostic> diagnostics)
    : Exception(string.Join(Environment.NewLine, diagnostics))
{
    /// <summary>All issues reported by the operation, including warnings.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; } = diagnostics;
}

/// <summary>Contains either a value with optional warnings or one or more errors.</summary>
public sealed class Result<T>
{
    private readonly T? value;

    private Result(T? value, IEnumerable<Diagnostic> diagnostics)
    {
        this.value = value;
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
    }

    /// <summary>Creates a successful result with optional warnings and input attribution.</summary>
    public static Result<T> Ok(T value, IEnumerable<Diagnostic>? warnings = null, SourceMap? sources = null) =>
        new(value, warnings ?? []) { Sources = sources };

    /// <summary>Original input locations when source tracking was requested.</summary>
    public SourceMap? Sources { get; private init; }

    /// <summary>Creates a failed result. At least one error is required.</summary>
    public static Result<T> Fail(params IEnumerable<Diagnostic> diagnostics)
    {
        var result = new Result<T>(default, diagnostics);
        if (!result.Failed)
            throw new ArgumentException("A failure needs at least one error.", nameof(diagnostics));
        return result;
    }

    /// <summary>Issues in the order reported by the operation.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
    /// <summary>Whether any diagnostic is an error.</summary>
    public bool Failed => Diagnostics.Any(d => d.Severity == Severity.Error);
    /// <summary>Whether the caller may access the value.</summary>
    public bool Success => !Failed;

    /// <summary>The result value. Throws SchemaQuillException on failure.</summary>
    public T Value
    {
        get
        {
            ThrowIfFailed();
            return value!;
        }
    }

    /// <summary>Throws SchemaQuillException if errors were reported.</summary>
    public void ThrowIfFailed()
    {
        if (Failed)
            throw new SchemaQuillException(Diagnostics);
    }
}
