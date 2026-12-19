using System.Reflection;

namespace SchemaQuill;

/// <summary>A mapping shared by schema generation, references and runtime helpers.</summary>
public interface IDataFormat
{
    /// <summary>Stable unique identifier used to select this provider.</summary>
    string Id { get; }
    /// <summary>Returns the document root name for formats with a named root.</summary>
    string? RootName(SchemaModel model) => null;
    /// <summary>Returns the member's display name, or null when ignored for this format.</summary>
    string? Map(SchemaModel model, SchemaMemberInfo member);
    /// <summary>Describes the effective mapping for human-readable documentation.</summary>
    string? Describe(SchemaModel model, SchemaMemberInfo member) => Map(model, member);
    /// <summary>Returns the serialized value of an enumeration field.</summary>
    string EnumName(FieldInfo field) => field.Name;
    /// <summary>Generates the schema with optional summaries keyed by reflected member.</summary>
    Result<string> GenerateSchema(SchemaModel model, IReadOnlyDictionary<MemberInfo, string>? summaries = null);
    /// <summary>Serializes through the underlying serializer without schema validation.</summary>
    Result<string> Serialize(SchemaModel model, object value);
    /// <summary>Serializes an example for subsequent validation and display.</summary>
    Result<string> SerializeExample(SchemaModel model, object value) => Serialize(model, value);
    /// <summary>Reads a value without prior schema validation. Use Runtime.Read for validated input.</summary>
    Result<object> Deserialize(SchemaModel model, string document);
    /// <summary>Validates a document against a schema without constructing model instances.</summary>
    Result<bool> Validate(string document, string schema, string? source = null);
}
