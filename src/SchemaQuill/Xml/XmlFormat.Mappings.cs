using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Serialization;

namespace SchemaQuill;

public sealed partial class XmlFormat
{
    private static readonly ConditionalWeakTable<SchemaModel, XmlMappings> Cache = new();

    private static XmlMappings Mappings(SchemaModel model) => Cache.GetValue(model, static m => new(m));

    private sealed class XmlMappings
    {
        public readonly SchemaType[] Types;
        public readonly Dictionary<SchemaMemberInfo, XmlAttributes> Members;
        public readonly Diagnostic? Error;
        public readonly Lazy<XmlSerializer> Serializer;
        public readonly bool OmitAbsentValues;
        public readonly bool HasNullableCollections;

        public XmlMappings(SchemaModel model)
        {
            Members = model.Types.Values.SelectMany(t => t.Members).ToDictionary(m => m, m => BuildMapping(model, m));
            Types = ReachableTypes(model, Members).ToArray();
            var members = Types.SelectMany(t => t.Members);
            HasNullableCollections = members.Any(m => m.IsCollection && m.Nullable && !Members[m].XmlIgnore);
            Error = ValidateMappings(model, members, Members) ?? ValidateEnumNames(Types) ?? ValidateGraph(Types);
            OmitAbsentValues = members.Any(m => IsNullableValue(m) && !m.Nullable && !Members[m].XmlIgnore);
            Serializer = new(() => new XmlSerializer(Contract(model, CreateImporter(model))));
        }
    }

    private static Diagnostic? ValidateGraph(SchemaType[] types)
    {
        foreach (var type in types.Select(t => t.Type))
        {
            if (IsCustomStruct(type) || typeof(IXmlSerializable).IsAssignableFrom(type) ||
                type != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
                return UnsupportedShape(type.Name);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
            foreach (var property in type.GetProperties(flags))
            {
                var owner = DeclarationOwner(property);
                if (owner.BaseType?.GetProperties(flags).Any(p => p.Name == property.Name) == true)
                    return new("SQ2002", "A hidden XML property cannot be mapped independently of its base declaration.",
                        Member: $"{type.Name}.{property.Name}", Suggestion: "Rename the property or use a virtual override.");
            }
        }
        return null;
    }

    private static Diagnostic UnsupportedShape(string identity) =>
        new("SQ2002", "The XML serializer would expand content outside the analyzed model.", Member: identity,
            Suggestion: "Use a mapped class for complex data and wrap nested collections in a mapped class.");

    private static bool IsCustomStruct(Type type) => type.IsValueType && !type.IsEnum &&
        Type.GetTypeCode(type) == TypeCode.Object && type != typeof(Guid) && type != typeof(TimeSpan) &&
        type != typeof(DateOnly) && type != typeof(TimeOnly) && type != typeof(DateTimeOffset);

    private static XmlAttributes Mapping(SchemaModel model, SchemaMemberInfo member) =>
        Mappings(model).Members.TryGetValue(member, out var mapping) ? mapping : BuildMapping(model, member);

    /// <summary>Returns the effective local name of the XML document element.</summary>
    public string RootName(SchemaModel model) => XmlConvert.EncodeLocalName(Root(model).ElementName);

    /// <summary>Returns the XML name of an enum value, including any <c>XmlEnum</c> override.</summary>
    public string EnumName(FieldInfo field) => XmlEnumName(field);

    private static string XmlEnumName(FieldInfo field) => field.GetCustomAttribute<XmlEnumAttribute>()?.Name ?? field.Name;

    private static Diagnostic? ValidateEnumNames(IEnumerable<SchemaType> types)
    {
        foreach (var type in types.Where(t => t.Type.IsEnum))
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (var field in type.Type.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.IsDefined(typeof(XmlIgnoreAttribute))) continue;
                var name = XmlEnumName(field);
                if (!names.Add(name))
                    return new("SQ2002", $"Duplicate XML enum name '{name}'.", Member: $"{type.Type.Name}.{field.Name}",
                        Suggestion: "Give each enum value a unique [XmlEnum] name.");
            }
        }
        return null;
    }

    /// <summary>Describes the wire mapping, including wrapper and item names for collections.</summary>
    public string? Describe(SchemaModel model, SchemaMemberInfo member)
    {
        var name = Map(model, member);
        if (name is null) return null;
        var mapping = Mapping(model, member);
        if (mapping.XmlAttribute is { } attribute) return "@" + XmlConvert.EncodeLocalName(attribute.AttributeName);
        name = XmlConvert.EncodeLocalName(name);
        var choices = ChoiceNames(model, member);
        if (choices.Count == 0)
        {
            if (mapping.XmlArray == null) return name;
            var item = XmlConvert.EncodeLocalName(mapping.XmlArrayItems[0]!.ElementName);
            if (item == "") item = CreateImporter(model).ImportTypeMapping(member.ValueType).XsdTypeName;
            return $"{name} / {item}";
        }
        var alternatives = string.Join(" | ", choices.Select(XmlConvert.EncodeLocalName));
        return mapping.XmlArray is null ? alternatives : $"{name} / {alternatives}";
    }

    /// <summary>Returns a member's XML name, prefixed with <c>@</c> for attributes, or null if ignored.</summary>
    public string? Map(SchemaModel model, SchemaMemberInfo member)
    {
        var mapping = Mapping(model, member);
        if (mapping.XmlIgnore) return null;
        if (mapping.XmlAttribute is { } attribute) return "@" + attribute.AttributeName;
        return mapping.XmlArray?.ElementName ?? mapping.XmlElements[0]!.ElementName;
    }

    /// <summary>Returns the effective alternative element names in <c>SchemaChoice</c> order.</summary>
    public IReadOnlyList<string> ChoiceNames(SchemaModel model, SchemaMemberInfo member)
    {
        var mapping = Mapping(model, member);
        if (mapping.XmlIgnore) return [];
        var alternatives = mapping.XmlElements.Cast<XmlElementAttribute>()
            .Select(e => (e.Type, e.ElementName))
            .Concat(mapping.XmlArrayItems.Cast<XmlArrayItemAttribute>().Select(e => (e.Type, e.ElementName)))
            .ToArray();
        if (member.Choices.Count == 0 && alternatives.Length < 2) return [];
        if (member.Choices.Count == alternatives.Length && member.Choices.All(c => alternatives.Any(a => a.Type == c.Type)))
            return member.Choices.Select(c => alternatives.First(a => a.Type == c.Type).ElementName).ToArray();
        return alternatives.Select(a => a.ElementName).ToArray();
    }

    private static XmlAttributes BuildMapping(SchemaModel model, SchemaMemberInfo member)
    {
        var attributes = new XmlAttributes(member.Property);
        if (attributes.XmlIgnore) return attributes;

        if (member.Choices is [var only])
        {
            if (attributes.XmlArrayItems.Count == 1) attributes.XmlArrayItems[0]!.Type ??= only.Type;
            if (attributes.XmlElements.Count == 1) attributes.XmlElements[0]!.Type ??= only.Type;
        }

        foreach (var choice in member.Choices)
        {
            if (member.IsCollection && attributes.XmlElements.Count == 0)
            {
                var item = attributes.XmlArrayItems.Cast<XmlArrayItemAttribute>().FirstOrDefault(i => i.Type == choice.Type);
                if (item == null) attributes.XmlArrayItems.Add(new(choice.Name, choice.Type));
                else if (item.ElementName == "") item.ElementName = choice.Name;
            }
            else
            {
                var element = attributes.XmlElements.Cast<XmlElementAttribute>().FirstOrDefault(e => e.Type == choice.Type);
                if (element == null) attributes.XmlElements.Add(new(choice.Name, choice.Type));
                else if (element.ElementName == "") element.ElementName = choice.Name;
            }
        }

        if (attributes.XmlElements.Count > 0)
        {
            foreach (XmlElementAttribute element in attributes.XmlElements)
            {
                if (element.ElementName == "") element.ElementName = member.Name;
                element.IsNullable = member.Nullable || IsNullableValue(member);
            }
        }
        else if (member.IsCollection)
        {
            attributes.XmlArray ??= new();
            attributes.XmlArray.IsNullable = member.Nullable;
            if (attributes.XmlArrayItems.Count == 0)
                attributes.XmlArrayItems.Add(new XmlArrayItemAttribute());
            foreach (XmlArrayItemAttribute item in attributes.XmlArrayItems)
                item.IsNullable = false;
            if (attributes.XmlArray.ElementName == "") attributes.XmlArray.ElementName = member.Name;
        }
        else if (attributes.XmlAttribute != null || !model.Options.UseXmlElements &&
            !member.Nullable && !IsNullableValue(member) &&
            (member.ValueType.IsValueType || member.ValueType == typeof(string) || member.ValueType == typeof(byte[])))
        {
            attributes.XmlAttribute ??= new();
            if (attributes.XmlAttribute.AttributeName == "") attributes.XmlAttribute.AttributeName = member.Name;
        }
        else
            attributes.XmlElements.Add(new(member.Name) { IsNullable = member.Nullable || IsNullableValue(member) });
        return attributes;
    }

    private static bool IsNullableValue(SchemaMemberInfo member) =>
        Nullable.GetUnderlyingType(member.Property.PropertyType) != null;

    private static IEnumerable<SchemaType> ReachableTypes(SchemaModel model, Dictionary<SchemaMemberInfo, XmlAttributes> mappings)
    {
        HashSet<Type> seen = [];
        Queue<Type> queue = new();
        queue.Enqueue(model.Root);
        while (queue.TryDequeue(out var current))
        {
            if (!seen.Add(current) || !model.Types.TryGetValue(current, out var type)) continue;
            yield return type;
            foreach (var member in type.Members)
            {
                if (mappings[member].XmlIgnore) continue;
                if (member.Choices.Count == 0) queue.Enqueue(member.ValueType);
                foreach (var choice in member.Choices) queue.Enqueue(choice.Type);
            }
        }
    }

    private static Diagnostic? ValidateMappings(SchemaModel model, IEnumerable<SchemaMemberInfo> members,
        Dictionary<SchemaMemberInfo, XmlAttributes> mappings)
    {
        if (HasUndeclaredInclude(model.Root, null))
            return IncludeError(model.Root.Name);
        foreach (var member in members)
        {
            var mapping = mappings[member];
            if (mapping.XmlIgnore) continue;
            if (IsCustomStruct(member.ValueType) || member.Choices.Any(c => IsCustomStruct(c.Type)))
                return UnsupportedShape(member.Identity);
            if ((!member.IsCollection || member.Nullable) && member.Property.SetMethod?.IsPublic != true)
                return new Diagnostic("SQ2002", "XML scalars and nullable collections need a public setter.",
                    Member: member.Identity, Suggestion: "Add a public setter or mark this property [XmlIgnore].");
            if (HasUndeclaredInclude(member.ValueType, member) ||
                member.Choices.Any(c => HasUndeclaredInclude(c.Type, member)))
                return IncludeError(member.Identity);
            foreach (XmlElementAttribute element in mapping.XmlElements)
                if (!Allows(member, element.Type))
                    return new Diagnostic("SQ2002", "An [XmlElement] type must match the declared type or a [SchemaChoice].",
                        Member: member.Identity);
            foreach (XmlArrayItemAttribute item in mapping.XmlArrayItems)
                if (!Allows(member, item.Type))
                    return new Diagnostic("SQ2002", "An [XmlArrayItem] type must match the declared item type or a [SchemaChoice].",
                        Member: member.Identity);
            if ((member.Nullable || IsNullableValue(member)) && mapping.XmlAttribute != null)
                return new Diagnostic("SQ2002", "A nullable member cannot use [XmlAttribute].",
                    Member: member.Identity, Suggestion: "Use [XmlElement] to represent this member.");
            if (member.Nullable && ValidateNil(model, member, mappings) is { } issue) return issue;
        }

        return null;
    }

    private static Diagnostic? ValidateNil(SchemaModel model, SchemaMemberInfo member,
        Dictionary<SchemaMemberInfo, XmlAttributes> mappings)
    {
        var mapping = mappings[member];
        if (member.IsCollection)
        {
            if (mapping.XmlArray != null) return null;
            return new("SQ2002", "A nullable collection needs a wrapper element for xsi:nil.",
                Member: member.Identity, Suggestion: "Replace [XmlElement] with [XmlArray] and [XmlArrayItem].");
        }
        if (mapping.XmlElements.Count > 1)
            return new("SQ2002", "A null choice has no unique element for xsi:nil.",
                Member: member.Identity, Suggestion: "Remove [SchemaNullable] or wrap the choice in a nullable object.");

        // XSD still requires attributes on an xsi:nil element. XmlSerializer
        // has no object to read those attributes from when writing null.
        var valueType = mapping.XmlElements[0]!.Type ?? member.ValueType;
        if (!model.Types.TryGetValue(valueType, out var target)) return null;
        var required = target.Members.FirstOrDefault(m =>
            m.Required && mappings[m] is { XmlIgnore: false, XmlAttribute: not null });
        if (required == null) return null;
        return new("SQ2002", $"A null value cannot supply the required XML attribute '{required.Identity}'.",
            Member: member.Identity, Suggestion: "Use [XmlElement] for required members of the nullable type or remove [SchemaNullable].");
    }

    private static bool HasUndeclaredInclude(Type type, SchemaMemberInfo? member) =>
        type.GetCustomAttributes<XmlIncludeAttribute>(inherit: true)
            .Any(include => member == null || !Allows(member, include.Type));

    private static Diagnostic IncludeError(string identity) =>
        new("SQ2002", "An [XmlInclude] introduces an undeclared XML type.", Member: identity,
            Suggestion: "Remove [XmlInclude] and declare alternatives with [SchemaChoice] on each applicable member.");

    private static bool Allows(SchemaMemberInfo member, Type? type) => member.Choices.Count > 0
        ? member.Choices.Any(c => c.Type == (type ?? member.ValueType))
        : type == null || type == member.ValueType || !member.IsCollection && type == member.Property.PropertyType;

    private static Type DeclarationOwner(PropertyInfo property) =>
        property.GetMethod?.GetBaseDefinition().DeclaringType ?? property.DeclaringType!;

    private static XmlReflectionImporter CreateImporter(SchemaModel model)
    {
        var overrides = new XmlAttributeOverrides();
        foreach (var type in Mappings(model).Types.Where(t => t.Type.IsClass))
        {
            foreach (var property in type.Type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                var member = type.Members.FirstOrDefault(m => m.Property == property);
                var owner = DeclarationOwner(property);
                // XmlSerializer exports virtual properties on the base type. A shared
                // base cannot hide the same property for just one alternative.
                var ignored = member == null || Mapping(model, member).XmlIgnore;
                if (overrides[owner, property.Name] is { } previous && previous.XmlIgnore != ignored)
                    throw new InvalidOperationException($"Conflicting XML visibility for '{owner.Name}.{property.Name}'.");
                for (var current = property.DeclaringType; current != null; current = current.BaseType)
                {
                    if (overrides[current, property.Name] == null)
                        overrides.Add(current, property.Name,
                            member == null || current != owner ? new XmlAttributes { XmlIgnore = true } : BuildMapping(model, member));
                    if (current == owner) break;
                }
            }
        }

        // XmlSerializer walks base declarations even when reflection on the leaf hides them.
        // Install exclusions last so a sibling's explicit binding always takes precedence.
        foreach (var type in Mappings(model).Types.Where(t => t.Type.IsClass))
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly;
            for (var owner = type.Type; owner != null; owner = owner.BaseType)
            {
                foreach (var member in owner.GetMembers(flags).Where(m => m is FieldInfo or PropertyInfo))
                    if (overrides[owner, member.Name] == null)
                        overrides.Add(owner, member.Name, new XmlAttributes { XmlIgnore = true });
            }
        }
        return new XmlReflectionImporter(overrides);
    }

    private static XmlTypeMapping Contract(SchemaModel model, XmlReflectionImporter importer) =>
        importer.ImportTypeMapping(model.Root, Root(model), null);

    private static XmlRootAttribute Root(SchemaModel model)
    {
        var root = model.Root.GetCustomAttribute<XmlRootAttribute>() ?? new();
        if (root.ElementName == "") root.ElementName = model.Name;
        root.IsNullable = false;
        return root;
    }
}
