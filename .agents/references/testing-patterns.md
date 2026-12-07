# ORBIT testing patterns

- Use the existing `tests/` projects and test helpers; do not add a new test framework for a routine change.
- For a bug, create a focused check that fails for the original behavior and passes with the fix when practical.
- Keep tests deterministic and independent of `ORBIT_Development`; database-backed tests use an explicitly named isolated database.
- Verify behavior through the real browser when the change affects the UI.
