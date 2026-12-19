---
title: "Person reference"
description: "Mailing preferences"
weight: 10
---

## Person

**XML root** `person`

Contact details and mailing preferences for one person.

A person may have several addresses. Keep the **primary address first**. When the contact method is `Post`, include a mailing address.

In XML, use the `preferred-contact` attribute. The following fragment shows the address list.

```xml
<addresses>
  <address street="Birkevej 8" city="Odense" />
</addresses>
```

In JSON, use the `contact` property. A person without a mailing address can use an empty array.

```json
{ "addresses": [] }
```

| Member | Type | Use | XML | JSON | Description |
| --- | --- | --- | --- | --- | --- |
| `name` | `String` | required | `@name` | `name` | Full name, in the person's preferred order. |
| `age` | `Int32` | optional, nullable | `age` | `age` | Age in completed years. Use an explicit null if the age is unknown. |
| `contact` | [ContactMethod](#contactmethod) | required | `@preferred-contact` | `contact` | Preferred way to receive updates. |
| `addresses` | [Address](#address) | optional, list | `addresses / address` | `addresses` | Mailing addresses in order of preference. |

## ContactMethod

How the person wants to be contacted.

| Member | Type | Use | XML | JSON | Description |
| --- | --- | --- | --- | --- | --- |
| `Email` | `enum` | value | `Email` | `Email` | Send a message to the registered email address. |
| `Post` | `enum` | value | `Post` | `Post` | Send a letter to the first mailing address. |

## Address

A postal destination.

| Member | Type | Use | XML | JSON | Description |
| --- | --- | --- | --- | --- | --- |
| `street` | `String` | required | `@street` | `street` | Street name and building number. |
| `city` | `String` | required | `@city` | `city` | Town or city on the mailing label. |

## Mail delivery (XML)

```xml
<person name="Lea Sørensen" preferred-contact="Post">
  <age>34</age>
  <addresses>
    <address street="Birkevej 8" city="Odense" />
  </addresses>
</person>
```

## Mail delivery (JSON)

```json
{
  "name": "Lea Sørensen",
  "age": 34,
  "contact": "Post",
  "addresses": [
    {
      "street": "Birkevej 8",
      "city": "Odense"
    }
  ]
}
```
