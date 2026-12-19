using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SchemaQuill;

internal sealed class JsonMapping
{
    private static readonly ConditionalWeakTable<SchemaModel, JsonMapping> cache = new();
    private readonly Dictionary<Type, List<(SchemaMemberInfo Member, string Name)>> members = [];
    private readonly Dictionary<SchemaMemberInfo, string> names = [];
    private readonly Dictionary<Type, IReadOnlyList<SchemaChoiceAttribute>> choices = [];

    public static JsonMapping For(SchemaModel model) => cache.GetValue(model, static m => new(m));

    public static string EnumName(FieldInfo field) =>
        field.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name ?? field.Name;

    private JsonMapping(SchemaModel model)
    {
        Visit(model, model.Root);
        Error = Validate(model);
        Options = CreateOptions(model);
    }

    public Diagnostic? Error { get; }
    public JsonSerializerOptions Options { get; }
    public string? Name(SchemaMemberInfo member) => names.GetValueOrDefault(member);
    public IReadOnlyList<(SchemaMemberInfo Member, string Name)> Members(Type type) =>
        members.TryGetValue(type, out var properties) ? properties : [];

    private void Visit(SchemaModel model, Type type)
    {
        if (!model.Types.TryGetValue(type, out var definition) || !members.TryAdd(type, [])) return;
        foreach (var member in definition.Members)
        {
            if (member.Property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition == JsonIgnoreCondition.Always)
                continue;
            var name = member.Property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? member.Name;
            names[member] = name;
            members[type].Add((member, name));
            if (member.Choices.Count == 0) Visit(model, member.ValueType);
            else
            {
                choices.TryAdd(member.ValueType, member.Choices);
                foreach (var choice in member.Choices) Visit(model, choice.Type);
            }
        }
    }

    private Diagnostic? Validate(SchemaModel model)
    {
        if (model.Root == typeof(object))
            return new("SQ3005", "Use a specific model type for the JSON root.");
        Dictionary<Type, SchemaMemberInfo> mappings = [];
        foreach (var (type, properties) in members)
        {
            if (!choices.ContainsKey(type) && (type.IsDefined(typeof(JsonDerivedTypeAttribute), false) ||
                type.IsDefined(typeof(JsonPolymorphicAttribute), false)))
                return new("SQ3005", $"Native JSON polymorphism on {type.Name} bypasses the schema.",
                    Member: type.Name, Suggestion: "Declare alternatives with [SchemaChoice] on the containing member.");
            HashSet<string> used = [];
            if (type.IsEnum)
            {
                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    var name = EnumName(field);
                    if (!used.Add(name))
                        return new("SQ3005", $"Duplicate JSON enum name '{name}' on {type.Name}.",
                            Member: $"{type.Name}.{field.Name}");
                }
                continue;
            }
            foreach (var (member, name) in properties)
            {
                if (member.ValueType == typeof(object))
                    return new("SQ3005", "Use a specific model type or an interface with JSON choices.", Member: member.Identity);
                if (!used.Add(name))
                    return new("SQ3005", $"Duplicate JSON name '{name}' on {type.Name}.", Member: member.Identity);
                if (!mappings.TryAdd(member.ValueType, member))
                {
                    var previous = mappings[member.ValueType];
                    if (!SameChoices(previous, member))
                        return new("SQ3005", $"JSON choices for {member.ValueType.Name} must match {previous.Identity}.",
                            Member: member.Identity, Suggestion: "Use the same discriminator names and types for this base type.");
                }
                foreach (var choice in member.Choices)
                {
                    var key = model.Options.JsonDiscriminator;
                    if (string.IsNullOrWhiteSpace(key) || members[choice.Type].Any(m => m.Name == key))
                        return new("SQ3005", $"Invalid or conflicting JSON discriminator '{key}'.", Member: member.Identity);
                }
            }
        }
        return null;
    }

    private static bool SameChoices(SchemaMemberInfo first, SchemaMemberInfo second) =>
        first.Choices.Count == second.Choices.Count && first.Choices.All(choice =>
            second.Choices.Any(other => other.Name == choice.Name && other.Type == choice.Type));

    private JsonSerializerOptions CreateOptions(SchemaModel model)
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (choices.TryGetValue(info.Type, out var alternatives))
            {
                info.PolymorphismOptions = new() { TypeDiscriminatorPropertyName = model.Options.JsonDiscriminator };
                foreach (var choice in alternatives)
                    info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(choice.Type, choice.Name));
                if (!alternatives.Any(choice => choice.Type == info.Type))
                    info.OnSerializing = _ => throw new JsonException($"Expected a declared choice for {info.Type.Name}.");
            }
            if (!members.TryGetValue(info.Type, out var properties))
            {
                if (info.Kind == JsonTypeInfoKind.Object && alternatives is null)
                    throw new JsonException($"JSON type {info.Type.Name} is outside the analyzed model.");
                return;
            }
            if (alternatives is null && info.Kind == JsonTypeInfoKind.Object && !info.Type.IsSealed)
            {
                var onSerializing = info.OnSerializing;
                info.OnSerializing = value =>
                {
                    if (value.GetType() != info.Type)
                        throw new JsonException($"Undeclared JSON subtype {value.GetType().Name} for {info.Type.Name}.");
                    onSerializing?.Invoke(value);
                };
            }
            foreach (var property in info.Properties.ToArray())
            {
                var (member, name) = properties.SingleOrDefault(m =>
                    property.AttributeProvider is PropertyInfo p && m.Member.Property.HasSameMetadataDefinitionAs(p));
                if (member is null)
                    info.Properties.Remove(property);
                else
                {
                    property.Name = name;
                    if (member.IsCollection && property.Set is null && property.AssociatedParameter is null)
                        property.ObjectCreationHandling = JsonObjectCreationHandling.Populate;
                    if (!property.PropertyType.IsValueType || Nullable.GetUnderlyingType(property.PropertyType) is not null)
                    {
                        property.IsGetNullable = member.Nullable || !member.Required;
                        property.IsSetNullable = member.Nullable;
                    }
                    if (!member.Required && !member.Nullable && property.ShouldSerialize is null)
                        property.ShouldSerialize = (_, value) => value is not null;
                }
            }
        });
        return new()
        {
            TypeInfoResolver = resolver,
            AllowOutOfOrderMetadataProperties = true,
            AllowDuplicateProperties = false,
            RespectNullableAnnotations = true,
            Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
        };
    }
}
