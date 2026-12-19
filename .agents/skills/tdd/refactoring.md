# Refactoring after green

Run the relevant checks before simplifying. Pick a small change that makes the tested behavior easier to understand.

- Give a repeated domain rule one name when its meaning is identical across callers.
- Use guard clauses to make invalid cases clear while retaining diagnostic order.
- Extract a private helper for a coherent operation. Keep tests focused on the public outcome.
- Remove redundant forwarding only when it has no public or compatibility role.

For example, common model traversal might be shared while HTML and LaTeX escaping remain separate. Verify all affected formats after each change. If a previously passing test fails, resolve that regression before starting the next cycle.

See [code simplification](../code-simplification/SKILL.md) for broader checks.
