using System.Reflection;
using System.Text.Json.Serialization;

namespace SchemaQuill;

/// <summary>Specifies the shared document root name.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class SchemaRootAttribute(string name) : Attribute
{
    /// <summary>Root name before any format-specific override.</summary>
    public string Name { get; } = name;
}

/// <summary>Maps a public property into the model, optionally renaming it.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SchemaMemberAttribute(string? name = null) : Attribute
{
    /// <summary>Shared name, or null to retain the CLR name.</summary>
    public string? Name { get; } = name;
}

/// <summary>Requires the property to be present, independently of whether null is permitted.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SchemaRequiredAttribute : Attribute;

/// <summary>Allows the property to be absent.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SchemaOptionalAttribute : Attribute;

/// <summary>Excludes a property from the shared model and built-in formats.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SchemaIgnoreAttribute : Attribute;

/// <summary>Allows explicit null on a property whose CLR type can represent it.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SchemaNullableAttribute : Attribute;

/// <summary>Declares one permitted concrete alternative for a property or its items.</summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public sealed class SchemaChoiceAttribute(string name, Type type) : Attribute
{
    /// <summary>Default XML element name and JSON discriminator value.</summary>
    public string Name { get; } = name;
    /// <summary>Concrete CLR type of the alternative.</summary>
    public Type Type { get; } = type;
}

/// <summary>Describes the shared property contract, with collections represented by their item type.</summary>
public sealed record SchemaMemberInfo(PropertyInfo Property, string Name, bool Required,
    bool Nullable, Type ValueType, bool IsCollection, IReadOnlyList<SchemaChoiceAttribute> Choices)
{
    /// <summary>Declaring type and CLR property name for diagnostics.</summary>
    public string Identity => $"{Property.DeclaringType!.Name}.{Property.Name}";
}

/// <summary>Describes an analyzed type and its mapped properties.</summary>
public sealed record SchemaType(Type Type, IReadOnlyList<SchemaMemberInfo> Members);
/// <summary>The root, reachable type graph and analysis settings shared by the providers.</summary>
public sealed record SchemaModel(Type Root, string Name, IReadOnlyDictionary<Type, SchemaType> Types, SchemaOptions Options);

/// <summary>Policy for unannotated public read/write properties.</summary>
public enum Unmapped
{
    /// <summary>Require an explicit mapping or exclusion.</summary>
    Error,
    /// <summary>Use the CLR property name.</summary>
    Include,
    /// <summary>Exclude unannotated properties.</summary>
    Ignore,
}
/// <summary>Presence policy when no property-level rule is supplied.</summary>
public enum Presence
{
    /// <summary>Require an explicit presence annotation.</summary>
    Explicit,
    /// <summary>Assume the member is required.</summary>
    Required,
    /// <summary>Assume the member may be omitted.</summary>
    Optional,
}

/// <summary>Immutable mapping conventions used throughout one analysis.</summary>
public sealed record SchemaOptions
{
    /// <summary>Policy for properties without a mapping. Defaults to Error.</summary>
    public Unmapped Unmapped { get; init; }
    /// <summary>Default presence rule. Defaults to Explicit.</summary>
    public Presence Presence { get; init; }
    /// <summary>Prefer XML child elements for simple values unless overridden.</summary>
    public bool UseXmlElements { get; init; }
    /// <summary>JSON property identifying a concrete alternative. Defaults to type.</summary>
    public string JsonDiscriminator { get; init; } = "type";
}

/// <summary>Provides model analysis and generation. Quill offers the same entry points with a shorter name.</summary>
public static partial class SchemaQuill
{
    // Limit the cache to a small set of configurations per root. Each run
    // still resolves documentation files, examples and diagnostics afresh.
    private static class Models<T>
    {
        internal static readonly Dictionary<SchemaOptions, Result<SchemaModel>> Cache = [];
    }

    /// <summary>Analyzes a root and its reachable types without building a serializer.</summary>
    public static Result<SchemaModel> Analyze<T>(SchemaOptions? options = null)
    {
        options ??= new();
        var cache = Models<T>.Cache;
        lock (cache)
        {
            if (cache.TryGetValue(options, out var existing)) return existing;
            var result = Analyze(typeof(T), options);
            if (cache.Count == 64) cache.Remove(cache.Keys.First());
            cache.Add(options, result);
            return result;
        }
    }

    private static Result<SchemaModel> Analyze(Type root, SchemaOptions options)
    {
        List<Diagnostic> errors = [];
        Dictionary<Type, SchemaType> types = [];
        void Visit(Type type)
        {
            if (types.ContainsKey(type)) return;
            var members = AnalyzeProperties(type, options, errors);
            types.Add(type, new(type, members));
            foreach (var member in members)
            {
                if (member.Choices.Count > 0)
                    foreach (var choice in member.Choices) Visit(choice.Type);
                else if (member.ValueType.IsEnum || member.ValueType.IsClass && member.ValueType != typeof(string)
                    && member.ValueType != typeof(byte[]))
                    Visit(member.ValueType);
            }
        }

        Visit(root);
        return errors.Count > 0 ? Result<SchemaModel>.Fail(errors)
            : Result<SchemaModel>.Ok(new(root, root.GetCustomAttribute<SchemaRootAttribute>()?.Name ?? root.Name,
                types.AsReadOnly(), options));
    }

    private static bool ConstructorBinds(Type type, PropertyInfo property)
    {
        var constructors = type.GetConstructors();
        var selected = constructors.Where(c => c.IsDefined(typeof(JsonConstructorAttribute))).ToArray();
        if (selected.Length == 0) selected = constructors;
        return selected.Length == 1 && selected[0].GetParameters().Any(parameter =>
            parameter.ParameterType == property.PropertyType &&
            string.Equals(parameter.Name, property.Name, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<SchemaMemberInfo> AnalyzeProperties(Type type, SchemaOptions options, List<Diagnostic> errors)
    {
        List<SchemaMemberInfo> members = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var p in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (p.IsDefined(typeof(SchemaIgnoreAttribute)) || p.GetIndexParameters().Length != 0)
                continue;
            var annotation = p.GetCustomAttribute<SchemaMemberAttribute>();
            var identity = $"{type.Name}.{p.Name}";
            if (annotation is null)
            {
                if (p.GetMethod?.IsPublic != true || p.SetMethod?.IsPublic != true || options.Unmapped == Unmapped.Ignore)
                    continue;
                if (options.Unmapped == Unmapped.Error)
                {
                    errors.Add(new("SQ001", "Add [SchemaMember] or [SchemaIgnore].", Member: identity));
                    continue;
                }
            }

            bool required = p.IsDefined(typeof(SchemaRequiredAttribute));
            bool optional = p.IsDefined(typeof(SchemaOptionalAttribute));
            if (required == optional && (required || options.Presence == Presence.Explicit))
                errors.Add(new("SQ002", "Specify exactly one of [SchemaRequired] and [SchemaOptional].", Member: identity));
            var declared = p.PropertyType;
            if (typeof(System.Collections.IDictionary).IsAssignableFrom(declared) ||
                declared.GetInterfaces().Prepend(declared).Any(t => t.IsGenericType &&
                    (t.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>) ||
                     t.GetGenericTypeDefinition() == typeof(IDictionary<,>))))
            {
                errors.Add(new("SQ006", "Dictionary mappings are unsupported. Use a list of named entries.", Member: identity));
                continue;
            }
            var sequence = declared == typeof(string) || declared == typeof(byte[]) ? null :
                declared.GetInterfaces().Prepend(declared).FirstOrDefault(t =>
                    t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IEnumerable<>));
            var item = sequence?.GetGenericArguments()[0] ?? declared;
            bool nullable = p.IsDefined(typeof(SchemaNullableAttribute));
            bool canPopulate = !nullable && sequence != null && !declared.IsArray &&
                typeof(ICollection<>).MakeGenericType(item).IsAssignableFrom(declared);
            if (p.GetMethod?.IsPublic != true ||
                p.SetMethod?.IsPublic != true && !canPopulate && !ConstructorBinds(type, p))
            {
                errors.Add(new("SQ007", "A mapped property needs a public getter and an input binding.",
                    Member: identity, Suggestion: "Provide a public setter, a matching constructor, a mutable collection or [SchemaIgnore]."));
                continue;
            }
            string name = annotation?.Name ?? p.Name;
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name))
                errors.Add(new("SQ003", $"Member name '{name}' must be nonempty and unique.", Member: identity));
            if (nullable && declared.IsValueType && Nullable.GetUnderlyingType(declared) is null)
                errors.Add(new("SQ004", "The CLR property must accept null to use [SchemaNullable].", Member: identity));

            var choices = p.GetCustomAttributes<SchemaChoiceAttribute>().ToList();
            if (choices.Any(c => string.IsNullOrWhiteSpace(c.Name) || !item.IsAssignableFrom(c.Type) || c.Type.IsAbstract)
                || choices.DistinctBy(c => c.Name).Count() != choices.Count
                || choices.DistinctBy(c => c.Type).Count() != choices.Count)
            {
                errors.Add(new("SQ005", $"Declare unique choice names and distinct concrete subtypes of {item.Name}.", Member: identity));
                continue;
            }
            members.Add(new(p, name, required || (!optional && options.Presence == Presence.Required),
                nullable, Nullable.GetUnderlyingType(item) ?? item, sequence is not null, choices.AsReadOnly()));
        }
        return members.AsReadOnly();
    }
}
