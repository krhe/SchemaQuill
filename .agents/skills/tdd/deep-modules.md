# Deep modules

A deep module provides a small interface to substantial behavior. It lets callers request an outcome without coordinating each implementation step.

For example, `SchemaQuill.Analyze<Person>()` can hide reflection, attribute lookup and traversal while returning a model the caller can inspect. Callers should not need to discover properties and assemble intermediate metadata to use that operation.

When an interface grows, ask which details the caller actually decides. Keep choices such as output format or file name explicit. Hide routine mechanics behind the operation. A wrapper that merely repeats each underlying method can increase the maintenance cost without improving the interface.

Apply this principle inside the requested scope. Preserve existing public APIs during a behavior-preserving refactor.
