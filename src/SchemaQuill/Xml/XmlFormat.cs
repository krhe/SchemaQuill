using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using System.Xml.Serialization;

namespace SchemaQuill;

/// <summary>Maps a schema model to XML documents and standalone XSD schemas.</summary>
public sealed partial class XmlFormat : IDataFormat, ISourceLocator
{
    /// <summary>Gets the format identifier, <c>xml</c>.</summary>
    public string Id => "xml";

    private readonly int maxCharacters;

    /// <summary>Uses the default limit of 10,485,760 characters per input.</summary>
    public XmlFormat() : this(10 * 1024 * 1024) { }

    /// <summary>Sets a positive character limit for each XML document and schema.</summary>
    public XmlFormat(int maxCharactersInDocument)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCharactersInDocument);
        maxCharacters = maxCharactersInDocument;
    }

    private Result<T> Execute<T>(SchemaModel model, Func<T> operation, string? document = null)
    {
        try
        {
            if (Mappings(model).Error is { } error) return Result<T>.Fail(error);
            return Result<T>.Ok(operation());
        }
        catch (XmlException ex)
        {
            var location = document == null ? null : new XmlSource(document, null).Span(ex.LineNumber, ex.LinePosition);
            return Result<T>.Fail(new Diagnostic("SQ2003", ex.Message, Location: location));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException or XmlSchemaException)
        {
            // Conversion errors may be thrown only after XmlSerializer has advanced
            // beyond the value. The schema validator can identify the actual node.
            SourceSpan? location = null;
            if (document != null && GenerateSchema(model) is { Success: true } schema)
                location = Validate(document, schema.Value).Diagnostics.FirstOrDefault()?.Location;
            return Result<T>.Fail(new Diagnostic("SQ2005", ex.GetBaseException().Message, Location: location));
        }
    }

    /// <summary>Serializes a value using the shared model and its XML overrides.</summary>
    public Result<string> Serialize(SchemaModel model, object value) => Execute(model, () =>
    {
        using var writer = new StringWriter();
        using (var output = XmlWriter.Create(writer, new XmlWriterSettings { OmitXmlDeclaration = true, Indent = true }))
            Mappings(model).Serializer.Value.Serialize(output, value, new XmlSerializerNamespaces([XmlQualifiedName.Empty]));
        var text = writer.ToString();
        // XmlSerializer always emits xsi:nil for Nullable<T>. Omit absent values
        // where the contract disallows an explicit null.
        if (Mappings(model).OmitAbsentValues)
        {
            var root = XElement.Parse(text, LoadOptions.PreserveWhitespace);
            Walk(model, value, root, (_, member, node) =>
            {
                if (member != null && IsNullableValue(member) && !member.Nullable && node is XElement element &&
                    element.Attribute(XName.Get("nil", XmlSchema.InstanceNamespace)) != null)
                    element.Remove();
            });
            text = root.ToString();
        }
        return text;
    });

    /// <summary>Associates deserialized objects and their members with locations in the original XML.</summary>
    public SourceMap Locate(SchemaModel model, string document, object value, string? source = null)
    {
        var root = Parse(document).Root!;
        var context = new XmlSource(document, source);
        var map = new SourceMap();
        Walk(model, value, root, (owner, member, node) =>
            map.Add(owner, member?.Property.Name, context.Span(node)), map);
        return map;
    }

    private static void Walk(SchemaModel model, object value, XElement node,
        Action<object, SchemaMemberInfo?, XObject> visit, SourceMap? inputMap = null)
    {
        if (!model.Types.TryGetValue(value.GetType(), out var type) || type.Type.IsEnum) return;
        visit(value, null, node);
        var typeNamespace = type.Type.GetCustomAttribute<XmlTypeAttribute>()?.Namespace ?? node.Name.NamespaceName;
        XName QualifiedName(string name, string? ns, XmlSchemaForm form, bool attribute = false)
        {
            var fallback = attribute && form != XmlSchemaForm.Qualified ? "" : typeNamespace;
            return XName.Get(XmlConvert.EncodeLocalName(name), form == XmlSchemaForm.Unqualified ? "" : ns ?? fallback);
        }

        foreach (var member in type.Members)
        {
            var mapping = Mapping(model, member);
            if (mapping.XmlIgnore) continue;
            if (mapping.XmlAttribute is { } attribute)
            {
                var name = QualifiedName(attribute.AttributeName, attribute.Namespace, attribute.Form, attribute: true);
                var attr = node.Attribute(name);
                if (attr != null) visit(value, member, attr);
                continue;
            }

            var nested = member.Property.GetValue(value);
            IEnumerable<XElement> children;
            if (mapping.XmlArray is { } array)
            {
                var wrapper = node.Element(QualifiedName(array.ElementName, array.Namespace, array.Form));
                if (wrapper == null) continue;
                if (nested != null) visit(nested, null, wrapper);
                if (!wrapper.HasElements) visit(value, member, wrapper);
                children = wrapper.Elements();
            }
            else
            {
                var names = mapping.XmlElements.Cast<XmlElementAttribute>()
                    .Select(e => QualifiedName(e.ElementName, e.Namespace, e.Form)).ToHashSet();
                children = node.Elements().Where(e => names.Contains(e.Name));
            }

            if (member.IsCollection && nested is System.Collections.IEnumerable list)
            {
                var elements = children.ToArray();
                foreach (var element in elements) visit(value, member, element);
                // A get-only list can already contain items before deserialization.
                // Keep the property spans but avoid guessing which object was read.
                var items = list.Cast<object>().Take(elements.Length + 1).ToArray();
                if (items.Length != elements.Length || inputMap != null && items.Length > 1 && !SourceMap.PreservesOrder(list))
                {
                    if (inputMap != null)
                        foreach (var item in items)
                            if (item != null && model.Types.ContainsKey(item.GetType())) inputMap.MarkUnavailable(item);
                    continue;
                }
                foreach (var (item, element) in items.Zip(elements))
                    if (item != null) Walk(model, item, element, visit, inputMap);
            }
            else if (children.FirstOrDefault() is { } single)
            {
                visit(value, member, single);
                if (nested != null) Walk(model, nested, single, visit, inputMap);
            }
        }
    }

    /// <summary>Deserializes XML using the model's serializer without a separate schema validation pass.</summary>
    public Result<object> Deserialize(SchemaModel model, string document) => Execute(model, () =>
    {
        var input = Parse(document);
        using var reader = input.CreateReader();
        var value = Mappings(model).Serializer.Value.Deserialize(reader)!;
        // XmlSerializer populates lists in place and may leave an empty list for a nil wrapper.
        if (Mappings(model).HasNullableCollections)
            Walk(model, value, input.Root!, (owner, member, node) =>
            {
                if (member is not { IsCollection: true, Nullable: true } || node is not XElement wrapper ||
                    wrapper.Attribute(XName.Get("nil", XmlSchema.InstanceNamespace))?.Value.Trim() is not ("true" or "1"))
                    return;
                member.Property.SetValue(owner, null);
                if (member.Property.GetValue(owner) != null)
                    throw new InvalidOperationException($"The setter for {member.Identity} did not retain null.");
            });
        return value;
    }, document);

    private XDocument Parse(string text)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = maxCharacters
        };
        // Bound nesting before any recursive schema or serializer processing.
        using (var probe = XmlReader.Create(new StringReader(text), settings))
            while (probe.Read())
                if (probe.Depth > 128) throw new XmlException("Maximum XML depth exceeded.");

        using var reader = XmlReader.Create(new StringReader(text), settings);
        return XDocument.Load(reader, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
    }

    private XmlSchemaSet Compile(string schema)
    {
        var schemas = new XmlSchemaSet { XmlResolver = null };
        using var schemaReader = Parse(schema).CreateReader();
        var parsed = XmlSchema.Read(schemaReader, null)!;
        if (parsed.Includes.Count > 0) throw new XmlSchemaException("External schemas are disabled.");
        schemas.Add(parsed);
        schemas.Compile();
        return schemas;
    }

    /// <summary>Validates an XML document against a self-contained XSD and reports source locations.</summary>
    public Result<bool> Validate(string document, string schema, string? source = null)
    {
        XmlSchemaSet schemas;
        try
        {
            schemas = Compile(schema);
        }
        catch (Exception ex) when (ex is XmlSchemaException or XmlException)
        {
            var context = new XmlSource(schema, "schema");
            var location = ex switch
            {
                XmlSchemaException xsd => context.Span(xsd.LineNumber, xsd.LinePosition),
                XmlException xml => context.Span(xml.LineNumber, xml.LinePosition),
                _ => null
            };
            return Result<bool>.Fail(new Diagnostic("SQ2004", ex.Message, Location: location,
                Suggestion: "Supply a well-formed, standalone XSD 1.0 schema."));
        }

        try
        {
            var input = Parse(document);
            var context = new XmlSource(document, source);
            var root = input.Root!;
            if (!schemas.GlobalElements.Contains(new XmlQualifiedName(root.Name.LocalName, root.Name.NamespaceName)))
            {
                var names = schemas.GlobalElements.Names.Cast<XmlQualifiedName>()
                    .Select(n => XName.Get(n.Name, n.Namespace).ToString()).Order(StringComparer.Ordinal).ToArray();
                return Result<bool>.Fail(new Diagnostic("SQ2001", $"The schema does not declare root '{root.Name}'.",
                    Location: context.Span(root), Expected: string.Join(" | ", names), Actual: root.Name.ToString(),
                    Suggestion: "Check the root element name and its namespace against the schema."));
            }

            // XDocument.Validate suppresses warnings. Use a validating reader over the parsed
            // document and only request detailed node/type information when validation fails.
            var settings = new XmlReaderSettings
            {
                ValidationType = ValidationType.Schema,
                Schemas = schemas,
                XmlResolver = null
            };
            settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
            List<XmlSchemaException> warnings = [];
            XmlSchemaException? firstError = null;
            settings.ValidationEventHandler += (_, e) =>
            {
                if (e.Severity == XmlSeverityType.Warning) warnings.Add(e.Exception);
                else firstError ??= e.Exception;
            };
            using (var reader = XmlReader.Create(input.CreateReader(), settings))
                while (reader.Read()) { }

            var diagnostics = WarningDiagnostics(input, context, warnings);
            if (firstError == null) return Result<bool>.Ok(true, diagnostics);

            List<(XObject Node, string Message)> errors = [];
            input.Validate(schemas, (sender, e) =>
            {
                if (e.Severity == XmlSeverityType.Error) errors.Add((sender as XObject ?? root, e.Message));
            }, addSchemaInfo: true);
            if (errors.Count == 0)
                return Result<bool>.Fail(diagnostics.Append(new("SQ2001", firstError.Message,
                    Location: context.Span(firstError.LineNumber, firstError.LinePosition))));
            return Result<bool>.Fail(diagnostics.Concat(
                errors.Select(error => ValidationDiagnostic(context, error.Node, error.Message))));
        }
        catch (XmlException ex)
        {
            var location = new XmlSource(document, source).Span(ex.LineNumber, ex.LinePosition);
            return Result<bool>.Fail(new Diagnostic("SQ2003", ex.Message, Location: location));
        }
    }

    private static IEnumerable<Diagnostic> WarningDiagnostics(XDocument input, XmlSource context,
        List<XmlSchemaException> warnings)
    {
        if (warnings.Count == 0) yield break;
        var positions = warnings.Select(w => (w.LineNumber, w.LinePosition)).ToHashSet();
        var nodes = input.Descendants().SelectMany(e => e.Attributes().Cast<XObject>().Prepend(e))
            .Where(node => positions.Contains(Position(node))).ToDictionary(node => Position(node));
        foreach (var warning in warnings)
        {
            var location = nodes.TryGetValue((warning.LineNumber, warning.LinePosition), out var node)
                ? context.Span(node) : context.Span(warning.LineNumber, warning.LinePosition);
            yield return new("SQ2001", warning.Message, Severity.Warning, Location: location);
        }

        static (int, int) Position(IXmlLineInfo info) => (info.LineNumber, info.LinePosition);
    }

    private static Diagnostic ValidationDiagnostic(XmlSource context, XObject node, string message)
    {
        var type = node switch
        {
            XAttribute attribute => attribute.GetSchemaInfo()?.SchemaType,
            XElement element => element.GetSchemaInfo()?.SchemaType,
            _ => null
        };
        string? actual = node switch
        {
            XAttribute attribute => attribute.Value,
            XElement { HasElements: false } element => element.Value,
            _ => null
        };
        var name = type?.QualifiedName;
        if (node is XElement owner && type is XmlSchemaComplexType complex)
        {
            foreach (XmlSchemaAttribute attribute in complex.AttributeUses.Values)
            {
                var key = attribute.QualifiedName;
                if (attribute.Use != XmlSchemaUse.Required || owner.Attribute(XName.Get(key.Name, key.Namespace)) != null ||
                    !message.Contains($"'{key}'", StringComparison.Ordinal)) continue;
                return new("SQ2001", message, Location: context.Span(owner), Expected: "@" + key.Name,
                    Actual: "missing", Suggestion: $"Add the required attribute '{key.Name}'.");
            }
            if (complex.ContentTypeParticle is XmlSchemaGroupBase { MinOccurs: > 0 } group and not XmlSchemaChoice)
            {
                foreach (var child in group.Items.OfType<XmlSchemaElement>())
                {
                    var key = child.QualifiedName;
                    if (child.MinOccurs == 0 || owner.Element(XName.Get(key.Name, key.Namespace)) != null) continue;
                    return new("SQ2001", message, Location: context.Span(owner), Expected: key.Name,
                        Actual: "missing", Suggestion: $"Add the required element '{key.Name}'.");
                }
            }
        }
        var expected = name == null || name.IsEmpty ? null :
            name.Namespace == XmlSchema.Namespace ? "xs:" + name.Name : name.Name;
        return new("SQ2001", message, Location: context.Span(node), Expected: expected, Actual: actual,
            Suggestion: expected == null ? "Check the element and attribute names, order and required members."
                : $"Use a value that satisfies the {expected} schema type.");
    }
}
