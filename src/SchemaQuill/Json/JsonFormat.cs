using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Pointer;
using Json.Schema;

namespace SchemaQuill;

/// <summary>Maps analyzed models to JSON documents and Draft 2020-12 schemas.</summary>
public sealed class JsonFormat : IDataFormat, ISourceLocator
{
    private readonly int maxCharacters;
    private Diagnostic TooLong => new("SQ3002", $"JSON document exceeds {maxCharacters} characters.");

    /// <summary>Uses the default limit of 10,485,760 characters per input.</summary>
    public JsonFormat() : this(10 * 1024 * 1024) { }

    /// <summary>Sets a positive character limit for each JSON document and schema.</summary>
    public JsonFormat(int maxCharactersInDocument)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCharactersInDocument);
        maxCharacters = maxCharactersInDocument;
    }

    /// <summary>Gets the format identifier <c>json</c>.</summary>
    public string Id => "json";

    /// <summary>Returns the JSON string for an enum field, including any explicit name override.</summary>
    public string EnumName(FieldInfo field) => JsonMapping.EnumName(field);

    /// <summary>Describes the JSON name and any discriminator alternatives for reference documentation.</summary>
    public string? Describe(SchemaModel model, SchemaMemberInfo member)
    {
        var name = Map(model, member);
        if (name is null || member.Choices.Count == 0) return name;
        var alternatives = string.Join(" | ", member.Choices.Select(c => c.Name));
        return $"{name} ({model.Options.JsonDiscriminator}: {alternatives})";
    }

    /// <summary>Returns the JSON property name, or null for ignored or unreachable members.</summary>
    public string? Map(SchemaModel model, SchemaMemberInfo member) => JsonMapping.For(model).Name(member);

    /// <summary>Generates a Draft 2020-12 schema with optional type, property and enum value descriptions.</summary>
    public Result<string> GenerateSchema(SchemaModel model, IReadOnlyDictionary<MemberInfo, string>? summaries = null) =>
        JsonMapping.For(model).Error is { } error
            ? Result<string>.Fail(error)
            : Result<string>.Ok(new JsonSchemaWriter(model, summaries).Write());

    /// <summary>Serializes a value to compact JSON without schema validation.</summary>
    public Result<string> Serialize(SchemaModel model, object value) => Serialize(model, value, false);

    /// <summary>Serializes an indented example for reference documentation.</summary>
    public Result<string> SerializeExample(SchemaModel model, object value) => Serialize(model, value, true);

    private static Result<string> Serialize(SchemaModel model, object value, bool example)
    {
        var mapping = JsonMapping.For(model);
        if (mapping.Error is { } error) return Result<string>.Fail(error);
        try
        {
            var options = mapping.Options;
            if (example)
            {
                options = new(options) { WriteIndented = true };
                options.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All);
            }
            return Result<string>.Ok(JsonSerializer.Serialize(value, model.Root, options));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return Result<string>.Fail(new Diagnostic("SQ3003", ex.Message));
        }
    }

    /// <summary>Deserializes JSON into the model's root type without schema validation.</summary>
    public Result<object> Deserialize(SchemaModel model, string document)
    {
        var mapping = JsonMapping.For(model);
        if (mapping.Error is { } error) return Result<object>.Fail(error);
        if (document.Length > maxCharacters) return Result<object>.Fail(TooLong);
        try
        {
            var value = JsonSerializer.Deserialize(document, model.Root, mapping.Options);
            return value is null
                ? Result<object>.Fail(new Diagnostic("SQ3003", $"Expected a {model.Root.Name} object, found null."))
                : Result<object>.Ok(value);
        }
        catch (JsonException ex)
        {
            var location = new JsonSource(document, null).ConversionError(ex);
            return Result<object>.Fail(new Diagnostic("SQ3003", ex.Message, Location: location));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return Result<object>.Fail(new Diagnostic("SQ3003", ex.Message));
        }
    }

    /// <summary>Maps deserialized objects and their members to JSON Pointer paths and input positions.</summary>
    public SourceMap Locate(SchemaModel model, string document, object value, string? source = null)
    {
        var mapping = JsonMapping.For(model);
        var spans = new JsonSource(document, source).Index();
        var map = new SourceMap();
        void Bind(object? instance, SourceSpan span)
        {
            if (instance is null || !model.Types.TryGetValue(instance.GetType(), out var type) || type.Type.IsEnum)
                return;
            map.Add(instance, null, span);
            foreach (var (member, name) in mapping.Members(type.Type))
            {
                if (!spans.TryGetValue(JsonSource.Child(span.Path, name), out var child)) continue;
                var property = member.Property;
                var item = property.GetValue(instance);
                if (member.IsCollection && item is System.Collections.IEnumerable items)
                {
                    map.Add(item, null, child);
                    // Populate can append to a getter-only list whose initial items have no source.
                    int count = 0;
                    while (spans.ContainsKey($"{child.Path}/{count}")) count++;
                    var elements = items.Cast<object?>().Take(count + 1).ToArray();
                    if (count > 0 && elements.Length == count)
                    {
                        bool ordered = count == 1 || SourceMap.PreservesOrder(items);
                        for (int i = 0; i < count; i++)
                        {
                            var elementSpan = spans[$"{child.Path}/{i}"];
                            map.Add(instance, property.Name, elementSpan);
                            if (ordered) Bind(elements[i], elementSpan);
                            else if (elements[i] is { } element && model.Types.ContainsKey(element.GetType()))
                                map.MarkUnavailable(element);
                        }
                        continue;
                    }
                }
                map.Add(instance, property.Name, child);
                Bind(item, child);
            }
        }
        Bind(value, spans[""]);
        return map;
    }

    /// <summary>Checks a JSON document against a Draft 2020-12 schema without fetching external schemas.</summary>
    public Result<bool> Validate(string document, string schema, string? source = null)
    {
        if (document.Length > maxCharacters) return Result<bool>.Fail(TooLong);
        if (schema.Length > maxCharacters)
            return Result<bool>.Fail(new Diagnostic("SQ3004", $"JSON schema exceeds {maxCharacters} characters."));
        JsonNode? instance;
        try
        {
            instance = JsonNode.Parse(document, documentOptions: new() { AllowDuplicateProperties = false });
        }
        catch (JsonException ex)
        {
            return Result<bool>.Fail(new Diagnostic("SQ3002", ex.Message, Location: new JsonSource(document, source).Error(ex)));
        }
        JsonNode? schemaNode;
        EvaluationResults result;
        try
        {
            var options = new EvaluationOptions { OutputFormat = OutputFormat.Hierarchical };
            options.SchemaRegistry.Fetch = uri => throw new JsonSchemaException($"Cannot load external schema '{uri}'.");
            schemaNode = JsonNode.Parse(schema, documentOptions: new() { AllowDuplicateProperties = false });
            if (!MetaSchemas.Draft202012.Evaluate(schemaNode, options).IsValid)
                return Result<bool>.Fail(new Diagnostic("SQ3004", "Invalid Draft 2020-12 JSON schema."));
            result = JsonSchema.FromText(schema).Evaluate(instance, options);
        }
        catch (Exception ex) when (ex is JsonException or JsonSchemaException or RefResolutionException
            or ArgumentException or FormatException or InvalidOperationException or NotSupportedException)
        {
            return Result<bool>.Fail(new Diagnostic("SQ3004", $"Invalid JSON schema. {ex.Message}"));
        }
        if (result.IsValid) return Result<bool>.Ok(true);
        var spans = new JsonSource(document, source).Index();
        return Result<bool>.Fail(Violations(result, spans, schemaNode, instance).Distinct().Take(100));
    }

    private static IEnumerable<Diagnostic> Violations(EvaluationResults result,
        IReadOnlyDictionary<string, SourceSpan> spans, JsonNode? schema, JsonNode? instance)
    {
        var children = result.Details.Where(child => !child.IsValid).ToList();
        if (children.Count > 0)
        {
            foreach (var child in children)
                foreach (var error in Violations(child, spans, schema, instance))
                    yield return error;
            yield break;
        }
        var path = result.InstanceLocation.ToString();
        var message = result.HasErrors ? string.Join(" ", result.Errors!.Values) : "Value is disallowed by the schema.";
        var issue = new Diagnostic("SQ3001", message, Location: spans.GetValueOrDefault(path));
        if (result.HasErrors && JsonPointer.TryParse(result.SchemaLocation.Fragment, out var pointer)
            && pointer.TryEvaluate(schema, out var node) && node is JsonObject rule
            && result.InstanceLocation.TryEvaluate(instance, out var value))
        {
            if (result.Errors!.ContainsKey("type") && rule["type"] is JsonValue type)
            {
                var expected = type.GetValue<string>();
                var actual = value?.GetValueKind() switch
                {
                    JsonValueKind.True or JsonValueKind.False => "boolean",
                    null => "null",
                    var kind => kind.ToString()!.ToLowerInvariant()
                };
                issue = issue with { Expected = expected, Actual = actual, Suggestion = $"Use a JSON {expected} value." };
            }
            else if (result.Errors.ContainsKey("required") && rule["required"] is JsonArray required
                && value is JsonObject obj)
            {
                var missing = string.Join(", ", required.Select(n => n!.GetValue<string>()).Where(n => !obj.ContainsKey(n)));
                issue = issue with { Expected = missing, Actual = "missing", Suggestion = $"Add {missing} to this object." };
            }
        }
        yield return issue;
    }
}
