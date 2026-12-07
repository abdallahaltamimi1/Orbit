# ORBIT performance checklist

- Capture a baseline for the affected page, endpoint, or query before optimizing.
- Inspect browser requests and rendering for UI work; inspect EF Core query shape and counts for data work.
- Preserve role, school, and subscription filters in every query or cache key.
- Make the smallest change and measure the same scenario afterward. Revert changes with no proven benefit.
