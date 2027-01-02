# SourceGit application tests

Run the suite from the repository root with .NET 10, Git, and the checked-out AvaloniaEdit submodule:

```sh
git submodule update --init --recursive
dotnet test --project tests/SourceGit.Tests/SourceGit.Tests.csproj -c Release -p:DisableAOT=true --report-trx --report-trx-filename sourcegit.trx --results-directory TestResults
```

The project uses **xUnit v3 and Microsoft.Testing.Platform (MTP)**. Root `global.json` selects .NET 10 native MTP integration; the test project sets `OutputType=Exe` and `UseMicrosoftTestingPlatformRunner=true`. Pass MTP options directly, without the older `--` bridge separator. VSTest options such as `--logger`, `--collect`, and `--filter` no longer apply.

The app test project remains outside the application's packaging solution, so use the explicit `--project` entry point above. `DisableAOT=true` applies to the app reference as well as the tests, keeping test compilation separate from native release publishing. The AvaloniaEdit submodule has its own test project and runner configuration; these commands run SourceGit's application tests.

## Run with full-suite coverage

This is the same unfiltered test run used by CI, with production-code coverage enabled:

```sh
dotnet test --project tests/SourceGit.Tests/SourceGit.Tests.csproj -c Release -p:DisableAOT=true --report-trx --report-trx-filename sourcegit.trx --results-directory TestResults --coverage --coverage-output-format cobertura --coverage-output coverage.cobertura.xml
```

All application tests contribute to the report. Microsoft coverage automatically loads `SourceGit.Tests/testconfig.json`, copied beside the test executable. Coverage includes the production `SourceGit` assembly and excludes the test and dependency assemblies. See [coverage configuration and measurements](coverage.md) for instrumentation scope, results, and the behavior map.

The reports are `TestResults/sourcegit.trx` and `TestResults/coverage.cobertura.xml`. The fixed coverage filename belongs to this single test-project run. Rendered PNGs remain under `tests/SourceGit.Tests/bin/Release/net10.0/TestScreenshots/` and are attached to the relevant test results. Generated results are ignored by Git.

Runner and reporting dependencies are declared in the [test project](SourceGit.Tests/SourceGit.Tests.csproj).

## Select or discover tests

Examples using xUnit's native MTP filters:

```sh
# One fixture.
dotnet test --project tests/SourceGit.Tests/SourceGit.Tests.csproj -c Release -p:DisableAOT=true --filter-class SourceGit.Tests.GitWorkingTreeTests

# One mutually exclusive test category: Unit, Integration, or Headless.
dotnet test --project tests/SourceGit.Tests/SourceGit.Tests.csproj -c Release -p:DisableAOT=true --filter-trait Category=Headless

# Discover the entire suite without executing it.
dotnet test --project tests/SourceGit.Tests/SourceGit.Tests.csproj -c Release -p:DisableAOT=true --list-tests
```

`--filter-method` accepts a fully qualified method name. Different filter types combine with AND; do not combine filters unless their intersection is intended. xUnit also supports [query filters](https://xunit.net/docs/query-filter-language) via `--filter-query` for more complex selections. A successful discovery run does not replace execution, and an accidental empty test selection remains an error.

After building, the test executable can also run directly:

```sh
dotnet tests/SourceGit.Tests/bin/Release/net10.0/SourceGit.Tests.dll --filter-trait Category=Headless
```

For xUnit XML and TRX reports from direct execution:

```sh
dotnet tests/SourceGit.Tests/bin/Release/net10.0/SourceGit.Tests.dll --report-xunit --report-xunit-filename sourcegit.xml --report-xunit-trx --report-xunit-trx-filename sourcegit.trx --results-directory TestResults
```

## Suite composition

Each case has one `Category` trait:

- **Unit** covers pure calculations and isolated temporary-file component checks.
- **Integration** invokes SourceGit's Git commands against disposable local repositories.
- **Headless** loads the real application resources, compiled XAML, fonts, and Skia renderer. Some cases also use local Git, but are counted in Headless to avoid overlap.

See [test composition](coverage.md#test-composition) for case counts and [behavior coverage by area](coverage.md#behavior-coverage-by-area) for the fixture map and remaining gaps.

## Isolation and repeatability

An xUnit assembly fixture configures unique temporary config/cache directories and the isolated Git environment before ordinary or headless tests run. All application tests run serially because preferences, environment variables, and Avalonia state are shared. The fixture stops the shared headless dispatcher before restoring the environment and deleting owned temporary files. Culture-specific fixtures restore their original formatting culture; individual tests restore changed preferences and close their windows.

The Git environment uses a private configuration, fixed test identity and timestamps, empty hooks/templates, disabled signing and interactive prompts, and file-only transport. It clears inherited Git overrides for the duration of the suite and restores them afterward. Git objects marked read-only on Windows are made writable during cleanup. No test uses an existing user repository.

AI fixtures use fake values in the temporary configuration, uniquely named temporary environment variables, and in-memory policy requests. They do not use the system keychain or send AI requests. Integration remotes are local bare repositories; no network service is needed after package restore.

The tests do not start SourceGit's desktop lifetime, repository watchers, or launcher services. Headless checks do not replace native window, clipboard, IME, drag/drop, credential helper, or external-tool validation.

## CI

The reusable [Tests workflow](../.github/workflows/test.yml) runs the entire project with coverage on Linux, Windows, and macOS and uploads the TRX report, Cobertura report, Markdown coverage summary, and rendered frames. Each job also displays its actual test count and line/branch totals in the GitHub Actions summary.

See the recorded [coverage measurements](coverage.md#microsoft-ci-measurements) and [publish and packaging results](../docs/avalonia-12-migration.md#ci-publish-validation) for job and artifact links.

Both [CI](../.github/workflows/ci.yml) and [Release](../.github/workflows/release.yml) invoke this workflow. Their package jobs require `needs: [build, tests, version]`: build, tests, and version preparation can run in parallel, but packaging waits for all three to succeed, including the complete test matrix. Release creation and asset upload follow successful packaging.

CI runs on pushes to `develop` and pull requests targeting `develop`; Release runs on `v*` tag pushes. The Tests workflow exposes `workflow_call` and `workflow_dispatch`, so it supports manual test-only runs without duplicating CI's push/PR triggers.

## References

- [xUnit and Microsoft.Testing.Platform](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform)
- [Avalonia headless xUnit tests](https://docs.avaloniaui.net/docs/testing/headless-xunit)
- [Microsoft.Testing.Platform code coverage](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-code-coverage)
