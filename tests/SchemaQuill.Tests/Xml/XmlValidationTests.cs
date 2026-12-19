using System.Xml.Serialization;

namespace SchemaQuill.Tests;

[TestClass]
public class XmlValidationTests
{
    [SchemaRoot("request")]
    public class Request
    {
        public static int Constructions { get; set; }
        public Request() => Constructions++;
    }

    [TestMethod]
    [DataRow(false, Severity.Warning, 1)]
    [DataRow(true, Severity.Error, 0)]
    public void ReadAppliesWarningPolicyToLaxWildcardBeforeConstruction(
        bool strict, Severity severity, int constructions)
    {
        const string schema = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="request">
                <xs:complexType>
                  <xs:sequence><xs:any processContents="lax"/></xs:sequence>
                </xs:complexType>
              </xs:element>
            </xs:schema>
            """;
        Request.Constructions = 0;
        var result = new XmlFormat().Read<Request>("<request><extra/></request>", schema,
            source: "request.xml", warningsAsErrors: strict);

        Assert.AreEqual(strict, result.Failed);
        Assert.AreEqual(constructions, Request.Constructions);
        var issue = result.Diagnostics.Single();
        Assert.AreEqual(severity, issue.Severity);
        Assert.AreEqual("request.xml", issue.Location?.Source);
        Assert.AreEqual("/request/extra", issue.Location?.Path);
    }

    [SchemaRoot("order")]
    public class Order
    {
        [SchemaMember("shipping"), SchemaRequired]
        public Address Shipping { get; set; } = new();
    }

    public class Address
    {
        [SchemaMember, SchemaRequired, XmlElement("postal-code")]
        public string Postcode { get; set; } = "";
    }

    [TestMethod]
    public void MissingNestedElementIdentifiesTheRequiredMemberAtItsOwner()
    {
        var result = new XmlFormat().Read<Order>("<order><shipping/></order>");

        Assert.IsTrue(result.Failed);
        var issue = result.Diagnostics.Single();
        Assert.AreEqual("Address.Postcode", issue.Member);
        Assert.AreEqual("postal-code", issue.Expected);
        Assert.AreEqual("missing", issue.Actual);
        Assert.AreEqual("/order/shipping", issue.Location?.Path);
    }
}
