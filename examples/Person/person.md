Contact details and mailing preferences for one person.

<!-- DETAILED -->

A person may have several addresses. Keep the **primary address first**. When the contact method is `Post`, include a mailing address.

<!-- format:xml -->
In XML, use the `preferred-contact` attribute. The following fragment shows the address list.

```xml
<addresses>
  <address street="Birkevej 8" city="Odense" />
</addresses>
```
<!-- /format -->

<!-- format:json -->
In JSON, use the `contact` property. A person without a mailing address can use an empty array.

```json
{ "addresses": [] }
```
<!-- /format -->
