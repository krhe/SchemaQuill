using System.Xml.Serialization;

namespace SchemaQuill.Examples;

[SchemaRoot("person"), DocumentationFile("person.md")]
public sealed class Person
{
    [SchemaMember("name"), SchemaRequired, Documentation("Full name, in the person's preferred order.")]
    public string Name { get; set; } = "";

    [SchemaMember("age"), SchemaOptional, SchemaNullable]
    [Documentation("Age in completed years. Use an explicit null if the age is unknown.")]
    public int? Age { get; set; }

    [SchemaMember("contact"), SchemaRequired, XmlAttribute("preferred-contact")]
    [Documentation("Preferred way to receive updates.")]
    public ContactMethod Contact { get; set; }

    [SchemaMember("addresses"), SchemaOptional, XmlArrayItem("address")]
    [Documentation("Mailing addresses in order of preference.")]
    public List<Address> Addresses { get; set; } = [];
}

[Documentation("How the person wants to be contacted.")]
public enum ContactMethod
{
    [Documentation("Send a message to the registered email address.")]
    Email,
    [Documentation("Send a letter to the first mailing address.")]
    Post
}

[Documentation("A postal destination.")]
public sealed class Address
{
    [SchemaMember("street"), SchemaRequired, Documentation("Street name and building number.")]
    public string Street { get; set; } = "";

    [SchemaMember("city"), SchemaRequired, Documentation("Town or city on the mailing label.")]
    public string City { get; set; } = "";
}
