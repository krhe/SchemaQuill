using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using System.Xml.Serialization;

namespace SchemaQuill;

public sealed partial class XmlFormat
{
    /// <summary>Exports a standalone XSD with member presence rules and optional documentation summaries.</summary>
    public Result<string> GenerateSchema(SchemaModel model,
        IReadOnlyDictionary<MemberInfo, string>? summaries = null) => Execute(model, () =>
    {
        var schemas = new XmlSchemas();
        var importer = CreateImporter(model);
        var contract = Contract(model, importer);
        new XmlSchemaExporter(schemas).ExportTypeMapping(contract);
        var schema = WriteSchema(schemas[0]);
        XNamespace xs = XmlSchema.Namespace;
        InlinePrimitives(schemas, schema);

        void Document(XElement? target, MemberInfo member)
        {
            if (target == null || target.Element(xs + "annotation") != null || summaries == null) return;
            if (!summaries.TryGetValue(member, out var summary))
            {
                if (member is not PropertyInfo property || property.ReflectedType == property.DeclaringType) return;
                var original = property.DeclaringType!.GetProperty(property.Name);
                if (original == null || !summaries.TryGetValue(original, out summary)) return;
            }
            target.AddFirst(new XElement(xs + "annotation", new XElement(xs + "documentation", summary)));
        }

        Dictionary<Type, XElement> declarations = [];
        XElement Declaration(Type owner)
        {
            if (declarations.TryGetValue(owner, out var found)) return found;
            var name = owner == model.Root ? contract.XsdTypeName :
                importer.ImportTypeMapping(owner, contract.Namespace).XsdTypeName;
            var declaration = schema.Elements(xs + (owner.IsEnum ? "simpleType" : "complexType"))
                .FirstOrDefault(t => (string?)t.Attribute("name") == name)
                ?? throw new InvalidOperationException($"No named XSD declaration was exported for '{owner.Name}'.");
            Document(declaration, owner);
            return declarations[owner] = declaration;
        }

        foreach (var type in Mappings(model).Types)
        {
            var declaration = Declaration(type.Type);
            if (!type.Type.IsEnum || summaries == null) continue;
            foreach (var field in type.Type.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var name = EnumName(field);
                Document(declaration.Descendants(xs + "enumeration")
                    .FirstOrDefault(facet => (string?)facet.Attribute("value") == name), field);
            }
        }

        foreach (var member in Mappings(model).Types.SelectMany(t => t.Members))
        {
            var name = Map(model, member);
            if (name == null) continue;
            var type = Declaration(DeclarationOwner(member.Property));
            var attribute = name.StartsWith('@');
            var declaration = type.Descendants(xs + (attribute ? "attribute" : "element"))
                .FirstOrDefault(d => (string?)d.Attribute("name") == XmlConvert.EncodeLocalName(name.TrimStart('@')))
                ?? throw new InvalidOperationException($"No XSD declaration was exported for '{member.Identity}'.");
            Document(declaration, member.Property);
            if (attribute)
                declaration.SetAttributeValue("use", member.Required ? "required" : "optional");
            else
            {
                var particle = declaration.Parent?.Name == xs + "choice" ? declaration.Parent : declaration;
                particle.SetAttributeValue("minOccurs", member.Required ? "1" : "0");
                if (particle.Name == xs + "choice")
                {
                    foreach (var alternative in particle.Elements(xs + "element"))
                    {
                        alternative.SetAttributeValue("minOccurs", "1");
                        alternative.SetAttributeValue("nillable", member.Nullable ? "true" : null);
                        Document(alternative, member.Property);
                    }
                }
                else declaration.SetAttributeValue("nillable", member.Nullable ? "true" : null);
            }
        }
        var text = schema.ToString();
        Compile(text);
        return text;
    });

    private static void InlinePrimitives(XmlSchemas schemas, XElement schema)
    {
        XNamespace xs = XmlSchema.Namespace;
        // XmlSchemaExporter puts Guid and other CLR primitives in a second
        // namespace. Inline their restrictions so the result stands alone.
        const string primitives = "http://microsoft.com/wsdl/types/";
        if (schemas[primitives] is { } imported)
        {
            var definitions = WriteSchema(imported).Elements(xs + "simpleType")
                .ToDictionary(e => e.Attribute("name")!.Value);
            foreach (var target in schema.Descendants().Where(e => e.Attribute("type") != null).ToArray())
            {
                var parts = target.Attribute("type")!.Value.Split(':');
                if (parts.Length != 2 || target.GetNamespaceOfPrefix(parts[0]) != primitives) continue;
                target.Attribute("type")!.Remove();
                target.Add(new XElement(xs + "simpleType", definitions[parts[1]].Elements()));
            }
            schema.Elements(xs + "import").Where(e => (string?)e.Attribute("namespace") == primitives).Remove();
        }
    }

    private static XElement WriteSchema(XmlSchema schema)
    {
        using var writer = new StringWriter();
        schema.Write(writer);
        return XElement.Parse(writer.ToString());
    }
}
