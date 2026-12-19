namespace SchemaQuill;

/// <summary>Validated read and write operations for data providers.</summary>
public static class Runtime
{
    /// <summary>Serializes the current value and validates it against the generated schema.</summary>
    public static Result<string> Write<T>(this IDataFormat format, T value, SchemaOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(value);
        var analysis = SchemaQuill.Analyze<T>(options);
        if (analysis.Failed) return Result<string>.Fail(analysis.Diagnostics);
        var schema = format.GenerateSchema(analysis.Value);
        if (schema.Failed) return schema;
        var output = format.Serialize(analysis.Value, value);
        if (output.Failed) return Result<string>.Fail(schema.Diagnostics.Concat(output.Diagnostics));
        var validation = format.Validate(output.Value, schema.Value);
        var diagnostics = schema.Diagnostics.Concat(output.Diagnostics).Concat(validation.Diagnostics);
        return validation.Failed
            ? Result<string>.Fail(diagnostics)
            : Result<string>.Ok(output.Value, diagnostics);
    }

    /// <summary>Validate against a supplied or generated schema before constructing the root object.</summary>
    public static Result<T> Read<T>(this IDataFormat format, string document, string? schema = null,
        string? source = null, SchemaOptions? options = null, bool trackSource = false, bool warningsAsErrors = false)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(document);
        var analysis = SchemaQuill.Analyze<T>(options);
        if (analysis.Failed) return Result<T>.Fail(analysis.Diagnostics);
        var model = analysis.Value;
        IReadOnlyList<Diagnostic> schemaDiagnostics = [];
        if (schema is null)
        {
            var generated = format.GenerateSchema(model);
            if (generated.Failed) return Result<T>.Fail(generated.Diagnostics);
            schema = generated.Value;
            schemaDiagnostics = generated.Diagnostics;
        }

        if (trackSource && format is not ISourceLocator)
            return Result<T>.Fail(schemaDiagnostics.Append(new("SQ101", $"Format '{format.Id}' cannot track source locations.")));
        Diagnostic Context(Diagnostic issue)
        {
            if (issue.Location is not { } location) return issue;
            var path = location.Path;
            if (issue.Actual == "missing" && issue.Expected is { } missing)
                path = format is JsonFormat ? JsonSource.Child(path, missing) : $"{path}/{missing}";
            return issue with
            {
                Location = location with { Source = location.Source ?? source },
                Member = issue.Member ?? FindMember(format, model, path)
            };
        }

        var validation = format.Validate(document, schema, source);
        Diagnostic ApplyPolicy(Diagnostic issue) => warningsAsErrors && issue.Severity == Severity.Warning
            ? issue with { Severity = Severity.Error } : issue;
        var checkedInput = schemaDiagnostics.Concat(validation.Diagnostics.Select(Context)).Select(ApplyPolicy).ToArray();
        if (checkedInput.Any(d => d.Severity == Severity.Error)) return Result<T>.Fail(checkedInput);
        var result = format.Deserialize(model, document);
        var diagnostics = checkedInput.Concat(result.Diagnostics.Select(Context).Select(ApplyPolicy)).ToArray();
        if (diagnostics.Any(d => d.Severity == Severity.Error)) return Result<T>.Fail(diagnostics);
        var sources = trackSource
            ? ((ISourceLocator)format).Locate(model, document, result.Value, source) : null;
        return Result<T>.Ok((T)result.Value, diagnostics, sources);
    }

    private static string? FindMember(IDataFormat format, SchemaModel model, string path)
    {
        if (!path.StartsWith('/')) return null;
        var xml = format as XmlFormat;
        var parts = path.Split('/').Skip(xml is null ? 1 : 2).Select(part =>
            xml is null ? part.Replace("~1", "/").Replace("~0", "~") :
                System.Xml.XmlConvert.DecodeName(part.Split('[')[0])).ToArray();

        var visited = new HashSet<(Type, int)>();
        IEnumerable<string> Resolve(Type owner, int index)
        {
            if (index >= parts.Length || !visited.Add((owner, index)) ||
                !model.Types.TryGetValue(owner, out var type)) yield break;
            foreach (var member in type.Members)
            {
                if (format.Map(model, member) is not { } name) continue;
                bool wrapped = member.IsCollection && (xml is null ||
                    !member.Property.IsDefined(typeof(System.Xml.Serialization.XmlElementAttribute), true));
                var choices = xml?.ChoiceNames(model, member) ?? [];
                if (wrapped || choices.Count == 0)
                {
                    if (name != parts[index]) continue;
                }
                else if (!choices.Contains(parts[index])) continue;
                int item = index + (wrapped ? 1 : 0);
                if (item >= parts.Length - 1)
                {
                    yield return member.Identity;
                    continue;
                }
                var targets = member.Choices.Count == 0 ? [member.ValueType] : member.Choices
                    .Where((_, i) => xml is null || i < choices.Count && choices[i] == parts[item])
                    .Select(choice => choice.Type).ToArray();
                foreach (var target in targets)
                    foreach (var result in Resolve(target, item + 1)) yield return result;
            }
        }

        var identities = Resolve(model.Root, 0).Distinct().Take(2).ToArray();
        return identities.Length == 1 ? identities[0] : null;
    }
}
