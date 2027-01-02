# Avalonia 12 migration

This document records the Avalonia 12 dependency and application changes, plus CI
publishing and packaging validation. See [the test guide](../tests/README.md) for
test commands and [the coverage report](../tests/coverage.md) for scope and measurements.

## Baseline and dependencies

This migration starts from SourceGit `197646fd4e4cdd344bc9baa21aaedfbb4de53865` (the `v2026.25` release on `master`), which uses Avalonia 11.3.22 and .NET 10. The target framework remains `net10.0`.

| Component | Migrated version |
| --- | --- |
| Avalonia, Desktop, Fonts.Inter, Themes.Fluent | 12.2.0 |
| Avalonia.Headless.XUnit (application tests) | 12.2.0 |
| Avalonia.Controls.DataGrid | 12.1.2 |
| AvaloniaUI.DiagnosticsSupport (Debug only) | 2.2.3 |
| SourceGit AvaloniaEdit fork | `358f2c9e4ac57667c0183bf68f8869b110a69b1e` on `patch-on-12.x` |
| TextMateSharp and TextMateSharp.Grammars | 2.0.4, pinned by the editor fork |
| Microsoft.SourceLink.GitHub (build dependency) | 10.0.404 |

Avalonia 12.2.0 is the stable framework release published on 23 November 2026. DataGrid has an independent release cycle; 12.1.2 supports the chosen framework. The existing Fluent theme is retained; this migration does not switch the app to the separate Fluent 2 theme.

The pinned editor fork retains SourceGit's newline handling, editor padding, IME handling, column-ruler correction, and invalid-visual-line guards. The root `Directory.Build.targets` overrides its central Avalonia versions to match the application. It also updates SourceLink because the fork's original 10.0.201 build dependency is affected by [GHSA-23fw-v26w-5fgq](https://github.com/advisories/GHSA-23fw-v26w-5fgq). Package auditing remains enabled.

## References

- [Official Avalonia 12 breaking changes](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes)
- [Avalonia 12.2.0 release](https://github.com/AvaloniaUI/Avalonia/releases/tag/12.2.0)
- [Avalonia 12.2.0 source](https://github.com/AvaloniaUI/Avalonia/tree/12.2.0)
- [Window and custom-title-bar guidance](https://docs.avaloniaui.net/docs/how-to/window-how-to)
- [DataGrid 12.1.2 release](https://github.com/AvaloniaUI/Avalonia.Controls.DataGrid/releases/tag/12.1.2)
- [Published AvaloniaEdit fork commit](https://github.com/sourcegit-org/AvaloniaEdit/commit/358f2c9e4ac57667c0183bf68f8869b110a69b1e)

## Application changes

- Replace removed window-chrome hints with `WindowDecorations`: Windows uses `BorderOnly`, macOS retains `Full`, and Linux keeps its native/custom frame preference. Remove the obsolete Windows maximized-padding and manual DWM workarounds while retaining the application's border state.
- Name `PART_VisualLayerManager` in both custom window templates so Avalonia 12 enables overlay popups and text-selection layers.
- Preserve Enter/Space command handling by overriding the new selection hook in `ListBoxEx`. Item containers now process selection before keyboard events bubble to the list. Regression probes for both keys failed against the original implementation on Avalonia 12 and passed with this change.
- Resolve branch-description popup ownership through the logical popup and its placement target, rather than assuming a `PopupRoot` visual root. This supports native and overlay popup hosts.
- Replace removed binding constructors with typed compiled bindings while retaining each binding's original direction and source. Update focus-event signatures and split text rendering options from geometric render options.
- Rename TextBox `Watermark` usages to `PlaceholderText`, update the clipboard extension namespace, and preserve PNG avatar output through the new encoder-options API.
- Remove the obsolete binding-plugin mutation. CommunityToolkit validation remains responsible for model validation; the application does not enable a second DataAnnotations validation layer.
- Replace the removed diagnostics package with the supported Debug-only integration, using exactly one startup hook. Opening the external DevTools viewer requires an Avalonia account sign-in.

Existing typed clipboard and drag-and-drop payloads, compiled XAML defaults, application themes, and .NET 10 targeting already fit Avalonia 12 and are retained.

## Build and publish

Use a current .NET 10 SDK and initialize the pinned editor submodule:

```sh
git submodule update --init --recursive
dotnet build SourceGit.slnx -c Debug
dotnet build SourceGit.slnx -c Release
dotnet publish src/SourceGit.csproj -c Release -r linux-x64 -p:TrimmerSingleWarn=false
```

Run the application tests and collect coverage using [the test instructions](../tests/README.md).

## CI publish validation

[CI run 46789194614](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614) on **2026-12-02** passed all **16 jobs** at commit [`e4e6d576`](https://github.com/miloszkukla/sourcegit/commit/e4e6d5769f2ec712de9334e9ca8dfd59420855af): six build/publish jobs, three application test jobs, six packaging jobs, and version preparation. Each publish used the normal Release configuration with `PublishAot=true` and no `DisableAOT` override. The logs show native-code generation, completed publish output, and successful artifact uploads. The build and test jobs used .NET SDK 10.0.404 / host runtime 10.0.15.

| Target | Native AOT publish | Packaging | Package artifact |
| --- | --- | --- | --- |
| Windows x64 | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143146999229) | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143151322992) | [package.win-x64](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/artifacts/15561641480) |
| Windows ARM64 | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143146999669) | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143151323078) | [package.win-arm64](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/artifacts/15561002501) |
| macOS Intel | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143146999450) | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143151323127) | [package.osx-x64](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/artifacts/15561046719) |
| macOS Apple Silicon | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143146999475) | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143151323128) | [package.osx-arm64](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/artifacts/15560537544) |
| Linux x64 | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143146999511) | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143151322970) | [package.linux-x64](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/artifacts/15561442968) |
| Linux ARM64 | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143146999629) | [Passed](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143151323090) | [package.linux-arm64](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/artifacts/15561313341) |

Packaging produced Windows ZIPs, macOS ZIPs containing `SourceGit.app`, and Linux AppImage, `.AppImage.zsync`, DEB, and RPM files for both architectures. macOS packaging completed ad-hoc signing and signature verification. All six package artifacts were uploaded successfully.

The same run passed the complete application suite with Microsoft coverage on Linux, Windows, and macOS. [Test counts, coverage reports, and artifacts](../tests/coverage.md#microsoft-ci-measurements) are recorded separately.

The workflow compiles, publishes, and packages native executables but does not launch them. Interactive native desktop behavior and execution of the published binaries remain separate from the managed/headless test results.

## DataGrid and Native AOT

Use `-p:TrimmerSingleWarn=false` when publishing to expose individual dependency diagnostics, as the [build workflow](../.github/workflows/build.yml) does. [IL3050](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/warnings/il3050) identifies calls that may require runtime code generation, which Native AOT does not support.

Each of the six successful publishes above emitted **three `IL3050` warnings**: one from `DataGrid.GenerateColumn` calling `Binding(String)`, and two from `TypeHelper.GetPropertyOrIndexer` calling `Type.MakeGenericType`. The two helper diagnostics have the same method-level message; source inspection of DataGrid 12.1.2 at commit `1e12211eb0c52a09e314ca57a344147c37d0a26c` identifies these call sites:

| Dependency code site | Relevant path |
| --- | --- |
| `DataGrid.GenerateColumn` creates a reflection-based `Binding` in [DataGridColumns.cs](https://github.com/AvaloniaUI/Avalonia.Controls.DataGrid/blob/1e12211eb0c52a09e314ca57a344147c37d0a26c/src/Avalonia.Controls.DataGrid/DataGridColumns.cs) | Automatic column generation. |
| `TypeHelper.GetPropertyOrIndexer` constructs `IList<T>` with `MakeGenericType` in [ReflectionHelper.cs](https://github.com/AvaloniaUI/Avalonia.Controls.DataGrid/blob/1e12211eb0c52a09e314ca57a344147c37d0a26c/src/Avalonia.Controls.DataGrid/Utils/ReflectionHelper.cs) | A bracketed indexer falls back to a generic collection interface after no default indexer is found and an element type is available. |
| The same helper constructs `IReadOnlyList<T>` with `MakeGenericType` | The same bracketed-indexer fallback. |

### Warning history

DataGrid AOT warnings predate this migration: successful upstream publishes at [`197646fd`](https://github.com/sourcegit-org/sourcegit/actions/runs/46335122721/job/141573583376) and [`db7c5583`](https://github.com/sourcegit-org/sourcegit/actions/runs/46643880140/job/142642827823) already reported aggregate `IL3053` warnings for `Avalonia.Controls.DataGrid`. Those logs group dependency warnings; [`TrimmerSingleWarn=false`](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/warnings/il3053) exposes individual diagnostics. The historical logs do not establish which exact warnings, or how many, were present.

- The two `MakeGenericType` call sites are unchanged: `ReflectionHelper.cs` is identical between DataGrid [11.3.13](https://github.com/AvaloniaUI/Avalonia.Controls.DataGrid/blob/f5a676546cbe80f7ecbf0908336d3f29bd494c75/src/Avalonia.Controls.DataGrid/Utils/ReflectionHelper.cs) and [12.1.2](https://github.com/AvaloniaUI/Avalonia.Controls.DataGrid/blob/1e12211eb0c52a09e314ca57a344147c37d0a26c/src/Avalonia.Controls.DataGrid/Utils/ReflectionHelper.cs).
- `GenerateColumn` already created a `Binding` before migration. Avalonia 12 changed `Binding` into a `ReflectionBinding` compatibility wrapper and added `RequiresDynamicCode` (compare [11.3.22](https://github.com/AvaloniaUI/Avalonia/blob/627ae9ef921621e27e7aa58df2796fbadb50af88/src/Markup/Avalonia.Markup/Data/Binding.cs) with [12.2.0](https://github.com/AvaloniaUI/Avalonia/blob/5d9e6d1b0e87337f74f233bead580db186412357/src/Markup/Avalonia.Markup/Data/Binding.cs)), exposing the current `GenerateColumn → Binding(String)` `IL3050` diagnostic.

### Application usage

[HistoriesCommitList](../src/Views/Histories.axaml.cs) disables automatic column generation, user sorting, editing, and DataGrid clipboard copying. Its [five template columns](../src/Views/Histories.axaml) use model-typed compiled templates without sort/indexer paths, and the application configures no DataGrid sort/group descriptors. Ordinary property segments and empty paths return before the helper's dynamic generic construction. Selection batching uses constant-name reflection on `NoSelectionChangeCount`; that operation is separate from the indexer and generic-construction paths above.

This configuration appears to avoid the three runtime paths, based on **source-level inference**. Native compilation and publishing succeed with these warnings present; their runtime reachability is not established by the publish step. Reassess this reasoning if auto-generated or bound columns, editing, grouping, or sort/indexer paths are introduced.

The [application project](../src/SourceGit.csproj) retains `SuppressTrimAnalysisWarnings=true`. The warning count above describes the observed AOT diagnostics under the production configuration; it is not an unsuppressed trimming audit.
