# Choosing test doubles

Exercise real annotated C# models, serializers, analyzers and generators together where practical. Small in-memory inputs usually expose the result directly.

- To verify an XML name, parse the serialized XML and inspect the relevant element or attribute.
- To verify file writing, write to a unique temporary directory owned by the test. Check the expected path and contents and clean up only that directory. Keep ordinary tests away from the tracked Person outputs.
- To simulate an external failure that is expensive or unreliable to reproduce, substitute only that boundary. Give the substitute a narrow operation with a typed result and a predictable failure.

Avoid mocking internal collaborators, reflection calls or renderer invocation counts. Do not expose private helpers or introduce a mocking dependency solely to observe internal work.
