# Testing

Test projects: Portal.Tests. Run `dotnet test -c Release` from the solution root. Review [CI](../.github/workflows/ci.yml) for the actual matrix. Regression priorities: path boundaries, overwrite policies, cancellation, integrity checks and interrupted transfers. Use deterministic fixtures, isolated temporary resources and sanitized data. Record environment, commands and failures; keep performance tests separate in `Portal.Benchmarks`.
