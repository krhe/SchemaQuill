---
name: code-review-and-quality
description: Review SchemaQuill code, tests, documentation and generated examples for correctness, compatibility, maintainability and validation gaps. Use for reviews and final checks.
---

# Code review and quality

Read the request, actual changes, surrounding code and available validation evidence. Keep review-only tasks read-only. Distinguish pre-existing behavior from regressions introduced by the change.

## Review by risk

1. **Correctness.** Trace an annotated model through the affected public operations. Check missing members, explicit names, required presence, nulls and failure reporting where relevant. Verify that serialization, validation, generated schemas and the reference text agree on shared rules.
2. **Compatibility.** Inspect public signatures, option defaults, diagnostics, accepted input and output names. Consider existing consumers and files written by previous versions.
3. **Input and output handling.** Review how user-supplied values reach XML, JSON, HTML, Markdown, Hugo or LaTeX. Check format-specific escaping, path handling and unintended overwrites. Look for leaked private data in errors and examples.
4. **Maintenance and cost.** Check naming, control flow, dependency changes and scope. Inspect recursive model traversal, repeated reflection and avoidable allocations when affected. Back performance claims with evidence.
5. **Verification.** Read the assertions and identify which regression would make them fail. Check the actual test selection and results. Examine changes under `examples/Person/generated` directly. CI does not compare the tracked examples.

For instance, a generated file can exist while missing a required field. Check whether a test inspects that field or exercises a validator that would reject its omission.

## Report findings

Lead with the most serious issue. Give the file and line, triggering input, observable impact and a focused correction. Use **Critical** for severe failures such as data loss, **Required** for contract violations or missing essential evidence, and **Optional** for improvements. Keep minor style preferences separate.

If there are no findings, say so. Finish with the checks performed, remaining uncertainty and any meaningful coverage gaps. Follow [repository validation guidance](../../../AGENTS.md#validation) when running checks.
