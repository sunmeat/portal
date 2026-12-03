# Contributing to Sunmeat.Portal

Contributions to local, temporary and in-memory storage, synchronization, backups and FTP integration are welcome. Discuss substantial changes in [issues](https://github.com/sunmeat/portal/issues).

1. Fork and clone the repository, then create a focused branch.
2. Use the SDK required by project files and [CI](.github/workflows/ci.yml).
3. Run `dotnet restore`, `dotnet build -c Release` and `dotnet test -c Release` from the solution root.
4. Add regression tests for path boundaries, overwrite policies, cancellation, integrity checks and interrupted transfers; update examples and English and Ukrainian documentation where applicable.
5. Submit a pull request explaining changes, compatibility and actual test results.

Avoid unrelated changes and secrets. Contributions follow the [MIT license](LICENSE) and [code of conduct](CODE_OF_CONDUCT.md).
