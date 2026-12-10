# Application test coverage and metrics

## Current scope

The complete SourceGit application suite contains **551 cases across 273 test methods and 41 fixtures**, running on xUnit v3 and Microsoft.Testing.Platform (MTP). It covers application models and workflows, Git integration, and Avalonia windowing, bindings, input, and rendering. The behavior map below describes the assertions protected by each fixture.

The AvaloniaEdit submodule has its own document, undo, anchors, editing, search, highlighting, TextMate, rendering, and collection tests. Those are separate from these application metrics. SourceGit's tests exercise its own use of the editor without duplicating that internal suite.

## Test composition

Each case has exactly one `Category` trait. Headless cases are counted separately even when they also use a local Git repository. Shares are rounded independently.

| Kind | Cases | Share of suite |
| --- | ---: | ---: |
| Unit/component | 360 | 65.3% |
| Git integration | 115 | 20.9% |
| Avalonia headless | 76 | 13.8% |
| **Total** | **551** | **100.0%** |

Unit/component includes some isolated temporary-file checks. The nine Git fixtures contribute 112 integration cases, and `ChatToolsTests` contributes three more. Headless coverage includes `ApplicationUiTests`, control fixtures, commit-graph tests, and eight UI-dependent view-model cases.

## Microsoft coverage configuration

The active collector is **Microsoft.Testing.Extensions.CodeCoverage 18.12.0**.

### Instrumentation scope

[SourceGit.Tests/testconfig.json](SourceGit.Tests/testconfig.json) defines the Microsoft collector settings under `codeCoverage.Configuration`. The file is copied beside the test executable and loaded automatically:

- Include the entire `SourceGit` production assembly, with no test-case or fixture filter.
- Respect explicit coverage opt-outs and `GeneratedCodeAttribute`.
- Retain automatic properties and authored lambda/closure code. Do not blanket-exclude `CompilerGeneratedAttribute`.
- Replace the collector's default filter lists with explicit settings using `mergeDefaults=false`.
- Do not discard an entire assembly because a source document is missing.
- Keep compiled XAML source mappings in scope alongside C# and code-behind.

Test builds set `AvaloniaXamlIlCompactHelperNames=false` to retain readable compiled-XAML helper names in coverage reports. Application publishing retains its normal Release settings.

### Collection and validation

The normal CI command is documented in [the test guide](README.md#run-with-full-suite-coverage). It uses the native .NET 10 MTP runner, `Microsoft.Testing.Extensions.TrxReport` 2.5.3, and `Microsoft.Testing.Extensions.CodeCoverage` 18.12.0. Each OS job writes `TestResults/coverage.cobertura.xml`, a TRX report, a Markdown coverage summary, and rendered frames. The job summary derives passed/total test counts and line/branch totals from the reports. Both CI and release packaging depend on the complete reusable test workflow succeeding.

### Microsoft CI measurements

[CI run 46789194614](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614) on **2026-12-02** tested commit [`e4e6d576`](https://github.com/miloszkukla/sourcegit/commit/e4e6d5769f2ec712de9334e9ca8dfd59420855af). Linux, Windows, and macOS each ran all **551 application tests** with Microsoft coverage enabled, with zero failures or skips. All three used .NET SDK 10.0.404 / runtime 10.0.15 and the collector configuration documented above.

| CI job | Passed / total | Lines covered / coverable | Line coverage | Branches covered / coverable | Branch coverage |
| --- | ---: | ---: | ---: | ---: | ---: |
| [Linux (`ubuntu-latest`)](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143146999487) | 551 / 551 | 10,421 / 63,835 | **16.32%** | 3,514 / 16,625 | **21.14%** |
| [Windows (`windows-latest`)](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143146999224) | 551 / 551 | 10,409 / 63,835 | **16.31%** | 3,504 / 16,625 | **21.08%** |
| [macOS (`macos-latest`, ARM64)](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/job/143146999227) | 551 / 551 | 10,420 / 63,835 | **16.32%** | 3,499 / 16,625 | **21.05%** |

The uploaded [Linux report artifact](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/artifacts/15561805209), [Windows report artifact](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/artifacts/15561915127), and [macOS report artifact](https://github.com/miloszkukla/sourcegit/actions/runs/46789194614/artifacts/15560901785) each contain a Cobertura report with one production module, `SourceGit`, and source mappings for **507 C# documents and 172 XAML documents**. The TRX reports have identical case identities across all three operating systems and each retains four PNG attachments matching the files under `TestScreenshots`. The integer coverage counts agree with the GitHub Actions summaries; percentages above are calculated from those counts and rounded to two decimals. The OS reports are separate measurements and are not averaged or added together.

When comparing runs, account for changes in the collector, instrumentation settings, and source revision. These can change the coverage denominator, so a percentage difference alone does not establish improved or reduced behavior coverage.

The same run completed all six Native AOT publishes and all six packaging jobs, with package artifacts uploaded for every runtime. See [CI publish and packaging validation](../docs/avalonia-12-migration.md#ci-publish-validation) for target-specific evidence, artifact links, and the observed DataGrid diagnostics.

## Behavior coverage by area

Each fixture below has direct assertions on public behavior. Parameterized cases exercise distinct validation rules, state transitions, or boundary values; the number of cases is not a completeness score.

### Models, parsing, and generated output

| Fixture | Behavior protected |
| --- | --- |
| `RefNameTests` | Git reference-name rules, invalid characters/components, and the branch-only `HEAD` reservation. |
| `RemoteTests` | Remote URL forms, SSH identity/port interpretation, visit URLs, host-specific pull-request routes, and escaping. |
| `GitMetadataTests` | Commit parents/decorators, current-head and merged state, friendly names, users, and natural sorting. |
| `LfsObjectTests`, `SafeDirectoriesTests` | LFS pointer parsing and rejection; safe-directory normalization, wildcard and path-boundary behavior. |
| `TemplateEngineTests`, `IssueTrackerTests` | Template tokens, slices, escaping and regex transforms; exact issue-match offsets, ordering, and overlap handling. |
| `DiffOptionTests` | Staged/unstaged/amend/revision/root comparisons, SHA-1/SHA-256 empty-tree selection, renamed/deleted files, reversal, and file-history bases. |
| `PatchGeneratorTests` | Complete patch text and raw bytes, file modes, missing final newlines, partial selections, side/reverse choices, multiple hunks, and coordinate adjustments for omitted changes. |
| `TextInlineChangeTests` | Empty/equal, word/Unicode, and merge-gap partitions for inline change ranges. |
| `CommitGraphTests` | Merge/head dot classification, row and parent-lane placement, existing-lane connector geometry/color/highlighting, current/selected ancestry highlighting, first-parent path and highlight rules. |
| `InteractiveRebaseTests` | Every todo action code and order; last completed commit selection, abbreviated/SHA-256 hashes, exact messages, and no-op malformed/unmatched input. |
| `BinaryFileTests` | Buffer refills in both directions, 8192-byte request limit, EOF/empty/missing reads, and disposal/file ownership. |
| `RepositoryStateTests` | History filter modes and path boundaries, independent history flags and arguments, recent-message order/capacity, public save/load, and custom-action ordering. |
| `StatisticsTests` | Fixed-date author/day aggregation and frequency ordering, labels, empty samples, display-scale boundaries, and calendar transitions. |
| `ConverterTests` | Public date serialization, file-size/SHA/title/badge formatting, and escaping boundaries. |

### Git integration in disposable repositories

| Fixture | Behavior protected |
| --- | --- |
| `GitCommandTests` | Command success/failure, logs and notifications, start failures, unborn/nonrepository queries, repository path resolution, bare repositories, and configuration values. |
| `GitWorkingTreeTests` | Exact index/worktree state tuples, pathspec staging/reset, selected/all discard categories, move/remove, force-overwrite, and assume-unchanged state. |
| `GitCommitAndRefsTests` | Commit messages/signoff, amend and author selection, empty commits, amend parent index/modes including executables and symlinks, branch lifecycle, force deletion, dirty checkout refusal/override, detached HEAD, and annotated/lightweight tags. |
| `GitHistoryTests` | Commit order/parents/authors/decorators, timestamp boundaries, search modes, unmerged branches, renamed-file history, revision/blob lookups, exact stored bytes, and blame groups. |
| `GitPathParsingTests` | Exact modified/renamed/copied path and state tuples from NUL-delimited output, including Unicode, spaces, literal arrows, quotes, tabs, and newlines. Uses Git tree/blob objects directly to exercise names unsupported by Windows filesystems. |
| `GitStashTests` | Push/apply with index options, untracked and staged-only choices, selected paths, keep-index, pop restoration of distinct index/worktree snapshots, drop/clear, branch restoration, and no-change behavior. |
| `GitDiffAndPatchTests` | Text bytes and line numbers, whitespace/CR flags, missing final newline, binary/LFS-pointer/gitlink results, new/deleted/untracked files, tracked/revision/mixed untracked patch application, empty/binary additions, and failures after earlier patch output. |
| `GitConflictAndHistoryEditingTests` | Conflict classification, ours/theirs before staging, binary conflicts, fast-forward success/divergent refusal and no-commit merge, cherry-pick/revert, ancestry/patch equivalence, auto-stash rebase, and interactive-rebase messages. |
| `GitRemotesAndWorktreesTests` | Local remote metadata, fetch/push tracking and tags, stale force-with-lease rejection, merge/rebase pull, clone into a spaced path, and worktree add/lock/remove/bare/detached behavior. |

Raw Git seeds repository state and checks independent outcomes such as exact file/index contents, commit identities, reference targets, and clean/dirty status. Remotes use only local file transport. These fixtures do not test hosted-service authentication or network failure behavior.

### View models and headless controls

| Fixture | Behavior protected |
| --- | --- |
| [ApplicationUiTests](SourceGit.Tests/ApplicationUiTests.cs) | Default/custom window templates and overlay popups; confirmation choices; Enter/Space bubbling and arrow/Shift selection; compiled branch-name binding and validation recovery; read-only revision rendering; diff-scroll binding across context replacement; branch descriptions in native and overlay popup hosts. |
| `TreeStateTests` | Independent change/branch/tag/submodule tree implementations, folders, filtering, separate local/remote sort preferences, expansion, and selection invariants. |
| `DiffNavigationTests` | Split-side padding, selection-to-combined coordinates, hunk boundaries, context identity, block/caret navigation, and navigation after applying a chunk. |
| `RepositoryOrganizationTests` | Repository normalization/reuse/automatic move and idempotence, group sorting/removal, workspace activation/reordering/deletion, and welcome-page filtering/expansion. |
| `RepositoryBranchStateTests` | Persisted pinned-branch preservation during incomplete filter/sort/toggle rebuilds and empty/failed refreshes; stale pruning only after an authoritative nonempty refresh, with filter-independent pin retention. |
| `WorkflowTests` | Conventional commit validation/composition/prefill, remote form validation and conditional SSH keys, push-URL validation, custom-action filtering/sorting, and launcher-page dirty/popup state. |
| `MergeConflictEditorTests` | Standard conflict parsing, four resolution orders, undo, invalid/repeated operations, unresolved-save refusal, and binary/missing files. The diff3 limitation below is separate. |
| `ChangeCollectionControlTests` | Real tree/grid/list mode selection, displayed items, collapsed-state refresh, empty input, and tree keyboard navigation. |
| `CommitMessageControlTests` | Subject-length guide boundaries, trailer suggestions/replacement/caret and key behavior, nonfirst suggestion acceptance with Tab/Enter, and built-in commit editor save/cancel callbacks. |
| `NavigationControlTests` | Go-to-line preview/clamping/invalid input, Enter/Escape/focus behavior, and split/combined diff mapping for present/omitted lines across context replacement. |
| [InputInteractionTests](SourceGit.Tests/Controls/InputInteractionTests.cs) | Headless clipboard paste normalizes spaces/tabs and preserves Unicode; typed repository drag-over yields `Move` while identical ordinary text yields `None`; Enter/Space/Ctrl+Space preserve both selected items and bubble once; focused Save activation with Space saves the exact message once and closes the window. |
| [ApplicationRenderingControlTests](SourceGit.Tests/Controls/ApplicationRenderingControlTests.cs) | Light/dark Welcome content/search brushes and localized placeholder; embedded Inter and JetBrains Mono NL fonts with usable glyphs; localized confirmation labels and one close-only caption control; exact combined/split diff documents and valid visual lines; combined wheel updates and split synchronization driven by either editor or the shared offset. |

These rendering assertions are smoke checks, not pixel baselines. Clipboard and drag tests exercise managed Avalonia paths; native OS clipboard integration and external drag/drop remain platform checks. The repository/text drag-over cases do not cover Welcome's separate file-drop behavior.

### AI configuration and local tools

| Fixture | Behavior protected |
| --- | --- |
| `ServiceTests` | Manual/discovered model-cache transitions and serialization that excludes cached credentials/results. |
| `ApiKeyTests` | Environment lookup at read time, literal plain-text behavior, single-service update/removal, persistence, and unaffected unrelated entries using fake values only. |
| `ExtraHeadersPolicyTests` | Exact header tuples after trimming/validation, values containing colons, existing headers, and exactly-once synchronous/asynchronous pipeline continuation. |
| `ChatToolsTests` | Malformed/missing/wrong-type/unsupported tool calls, call identity, selected staged diffs, renames, and an empty tool response after a failed local Git read. |

## Known diff3 result-preview defect

`MergeConflictEditor.RefreshDisplayData` has a pre-existing diff3 result-preview defect. For this input:

```csharp
var input = """
    prefix
    <<<<<<< HEAD
    ours
    ||||||| base
    base
    =======
    theirs
    >>>>>>> branch
    suffix
    """;
```

Constructing the editor and selecting `UseOurs` should display `prefix`, `ours`, `suffix`. The actual nonpadding `ResultLines` contain only `prefix`, `ours`. The suffix is also absent from the unresolved result preview, although it remains present in `OursLines`.

The parser removes the diff3 base section from display arrays, while refresh advances through them using original-file conflict indices. This implementation is identical before and after the Avalonia 12 migration. The separate save routine reconstructs content from `_originalContent`; the reproduction establishes a display defect, not saved-file corruption.

Correct diff3 preview behavior remains uncovered; its production fix should include a regression test.

## Remaining boundaries

- Native window decorations, system clipboard, IME, drag/drop, OS dialogs, credential/keychain integration, and external editors/tools need platform-level validation.
- AI response streaming, remote authentication/network errors, LFS transport, and update services need controlled service seams or dedicated integration environments. Current AI tests never send an API request.
- Full launcher startup, repository watcher/timer lifecycles, background refresh races, and successful merge-editor save/stage callbacks need a managed application-lifetime fixture. The command layer and direct view-model behavior are covered independently.

See [README.md](README.md) for run commands, isolation, application coverage, and CI artifacts.
