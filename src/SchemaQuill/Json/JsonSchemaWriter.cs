using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SchemaQuill;

internal sealed class JsonSchemaWriter(SchemaModel model, IReadOnlyDictionary<MemberInfo, string>? summaries)
{
    private readonly JsonObject definitions = [];
    private readonly Dictionary<(Type, string?), string> references = new() { [(model.Root, null)] = "#" };

    public string Write()
    {
        var root = ObjectSchema(model.Root);
        root.Insert(0, "$schema", "https://json-schema.org/draft/2020-12/schema");
        if (definitions.Count != 0) root["$defs"] = definitions;
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private JsonObject ObjectSchema(Type type, string? tag = null)
    {
        JsonObject properties = [];
        JsonArray required = [];
        if (tag is not null)
        {
            properties[model.Options.JsonDiscriminator] = new JsonObject { ["const"] = tag };
            required.Add(model.Options.JsonDiscriminator);
        }
        foreach (var (member, name) in JsonMapping.For(model).Members(type))
        {
            JsonObject schema;
            if (member.Choices.Count == 0)
                schema = ValueSchema(member.ValueType);
            else
            {
                JsonArray branches = [];
                foreach (var choice in member.Choices) branches.Add(Reference(choice.Type, choice.Name));
                schema = new() { ["oneOf"] = branches };
            }
            if (member.IsCollection)
                schema = new() { ["type"] = "array", ["items"] = schema };
            if (member.Nullable)
                schema = new() { ["anyOf"] = new JsonArray(schema, new JsonObject { ["type"] = "null" }) };
            if (summaries?.TryGetValue(member.Property, out var description) == true)
                schema["description"] = description;
            properties.Add(name, schema);
            if (member.Required) required.Add(name);
        }
        JsonObject result = new()
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required,
            ["additionalProperties"] = false
        };
        if (summaries?.TryGetValue(type, out var summary) == true)
            result["description"] = summary;
        return result;
    }

    private JsonObject ValueSchema(Type type)
    {
        if (type.IsEnum)
        {
            JsonArray values = [];
            JsonArray alternatives = [];
            bool documented = false;
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var name = JsonMapping.EnumName(field);
                values.Add(name);
                JsonObject alternative = new() { ["const"] = name };
                if (summaries?.TryGetValue(field, out var summary) == true && !string.IsNullOrWhiteSpace(summary))
                {
                    alternative["description"] = summary;
                    documented = true;
                }
                alternatives.Add(alternative);
            }
            JsonObject schema = new() { ["type"] = "string", ["enum"] = values };
            if (documented) schema["oneOf"] = alternatives;
            // Reserve the outer description for the property using this enum.
            if (summaries?.TryGetValue(type, out var description) == true && !string.IsNullOrWhiteSpace(description))
                schema["allOf"] = new JsonArray(new JsonObject { ["description"] = description });
            return schema;
        }
        if (!model.Types.ContainsKey(type))
            return Type.GetTypeCode(type) switch
            {
                TypeCode.Boolean => new() { ["type"] = "boolean" },
                TypeCode.Byte => Integer(byte.MinValue, byte.MaxValue),
                TypeCode.SByte => Integer(sbyte.MinValue, sbyte.MaxValue),
                TypeCode.Int16 => Integer(short.MinValue, short.MaxValue),
                TypeCode.UInt16 => Integer(ushort.MinValue, ushort.MaxValue),
                TypeCode.Int32 => Integer(int.MinValue, int.MaxValue),
                TypeCode.UInt32 => Integer(uint.MinValue, uint.MaxValue),
                TypeCode.Int64 => Integer(long.MinValue, long.MaxValue),
                TypeCode.UInt64 => Integer(ulong.MinValue, ulong.MaxValue),
                TypeCode.Single or TypeCode.Double or TypeCode.Decimal => new() { ["type"] = "number" },
                _ => new() { ["type"] = "string" }
            };
        return Reference(type, null);
    }

    private JsonObject Reference(Type type, string? tag)
    {
        if (!references.TryGetValue((type, tag), out var reference))
        {
            var key = type.Name;
            for (var i = 2; definitions.ContainsKey(key); i++) key = type.Name + i;
            references[(type, tag)] = reference = "#/$defs/" + key;
            definitions[key] = null;
            definitions[key] = ObjectSchema(type, tag);
        }
        return new() { ["$ref"] = reference };
    }

    private static JsonObject Integer(decimal min, decimal max) =>
        new() { ["type"] = "integer", ["minimum"] = min, ["maximum"] = max };
}
