using System.Text.Json;

using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class RepositoryStateTests
    {
        [Fact]
        public void UpdateHistoryFilters_AddDuplicateSwitchModeAndRemove_PreservesModeInvariant()
        {
            var state = new RepositoryUIStates();
            Assert.Equal(FilterMode.None, state.GetHistoryFilterMode());

            Assert.True(state.UpdateHistoryFilters("refs/heads/main", FilterType.LocalBranch, FilterMode.Included));
            Assert.False(state.UpdateHistoryFilters("refs/heads/main", FilterType.LocalBranch, FilterMode.Included));
            Assert.True(state.UpdateHistoryFilters("v1", FilterType.Tag, FilterMode.Included));
            Assert.Multiple(
                () => Assert.Equal(new[]
                {
                    ("refs/heads/main", FilterType.LocalBranch, FilterMode.Included),
                    ("v1", FilterType.Tag, FilterMode.Included),
                }, Filters(state)),
                () => Assert.Equal(FilterMode.Included, state.GetHistoryFilterMode("v1")),
                () => Assert.Equal(new Dictionary<string, FilterMode>
                {
                    ["refs/heads/main"] = FilterMode.Included,
                    ["v1"] = FilterMode.Included,
                }.OrderBy(pair => pair.Key, StringComparer.Ordinal), state.GetHistoryFiltersMap().OrderBy(pair => pair.Key, StringComparer.Ordinal)));

            Assert.True(state.UpdateHistoryFilters("refs/remotes/origin/old", FilterType.RemoteBranch, FilterMode.Excluded));
            Assert.Equal(new[] { ("refs/remotes/origin/old", FilterType.RemoteBranch, FilterMode.Excluded) }, Filters(state));
            Assert.Equal(FilterMode.Excluded, state.GetHistoryFilterMode());

            Assert.False(state.UpdateHistoryFilters("refs/remotes/origin/old", FilterType.LocalBranch, FilterMode.None));
            Assert.True(state.UpdateHistoryFilters("refs/remotes/origin/old", FilterType.RemoteBranch, FilterMode.None));
            Assert.False(state.UpdateHistoryFilters("missing", FilterType.Tag, FilterMode.None));
            Assert.Multiple(
                () => Assert.Empty(state.HistoryFilters),
                () => Assert.Equal(FilterMode.None, state.GetHistoryFilterMode()),
                () => Assert.Equal(FilterMode.None, state.GetHistoryFilterMode("missing")));
        }

        [Fact]
        public void HistoryFilters_FolderCoverageAndRemoval_RespectTypeAndPathBoundaries()
        {
            var state = new RepositoryUIStates
            {
                HistoryFilters =
                [
                    new("refs/heads/feature", FilterType.LocalBranchFolder, FilterMode.Included),
                    new("refs/heads/feature/a", FilterType.LocalBranch, FilterMode.Included),
                    new("refs/heads/features/a", FilterType.LocalBranch, FilterMode.Included),
                    new("refs/heads/feature/tag", FilterType.Tag, FilterMode.Included),
                ],
            };

            Assert.Multiple(
                () => Assert.True(state.IsCoveredByFolderFilter("refs/heads/feature/a", FilterType.LocalBranchFolder)),
                () => Assert.False(state.IsCoveredByFolderFilter("refs/heads/features/a", FilterType.LocalBranchFolder)),
                () => Assert.False(state.IsCoveredByFolderFilter("refs/heads/feature", FilterType.LocalBranchFolder)),
                () => Assert.False(state.IsCoveredByFolderFilter("refs/heads/feature/a", FilterType.RemoteBranchFolder)));

            state.RemoveBranchFiltersByPrefix("refs/heads/feature");
            Assert.Equal(new[]
            {
                ("refs/heads/feature", FilterType.LocalBranchFolder, FilterMode.Included),
                ("refs/heads/features/a", FilterType.LocalBranch, FilterMode.Included),
                ("refs/heads/feature/tag", FilterType.Tag, FilterMode.Included),
            }, Filters(state));

            state.RemoveHistoryFilter("refs/heads/feature", FilterType.LocalBranch);
            Assert.Equal(3, state.HistoryFilters.Count);
            state.RemoveHistoryFilter("refs/heads/feature", FilterType.LocalBranchFolder);
            Assert.Equal(new[]
            {
                ("refs/heads/features/a", FilterType.LocalBranch, FilterMode.Included),
                ("refs/heads/feature/tag", FilterType.Tag, FilterMode.Included),
            }, Filters(state));
        }

        [Fact]
        public void RenameBranchFilter_IdenticalNamesAcrossTypes_RenamesOnlyLocalBranch()
        {
            var state = new RepositoryUIStates
            {
                HistoryFilters =
                [
                    new("refs/heads/old", FilterType.Tag, FilterMode.Included),
                    new("refs/heads/old", FilterType.RemoteBranch, FilterMode.Included),
                    new("refs/heads/old", FilterType.LocalBranch, FilterMode.Included),
                    new("refs/heads/older", FilterType.LocalBranch, FilterMode.Included),
                ],
            };

            state.RenameBranchFilter("refs/heads/old", "refs/heads/new");

            Assert.Equal(new[]
            {
                ("refs/heads/old", FilterType.Tag, FilterMode.Included),
                ("refs/heads/old", FilterType.RemoteBranch, FilterMode.Included),
                ("refs/heads/new", FilterType.LocalBranch, FilterMode.Included),
                ("refs/heads/older", FilterType.LocalBranch, FilterMode.Included),
            }, Filters(state));
        }

        [Fact]
        public void BuildHistoryParams_NormalAndFocusedModes_EmitFlagsAndReferenceScopes()
        {
            var state = new RepositoryUIStates();

            Assert.Equal("--date-order --branches --remotes --tags HEAD", state.BuildHistoryParams_NormalMode(""));
            Assert.Equal("--date-order HEAD ", state.BuildHistoryParams_FocusOnCurrentBranchMode(""));

            state.EnableTopoOrderInHistory = true;
            state.HistoryShowFlags = HistoryShowFlags.Reflog | HistoryShowFlags.FirstParentOnly | HistoryShowFlags.SimplifyByDecoration;

            Assert.Multiple(
                () => Assert.Equal("--topo-order --reflog --first-parent --simplify-by-decoration --branches --remotes --tags HEAD", state.BuildHistoryParams_NormalMode("")),
                () => Assert.Equal("--topo-order --first-parent --simplify-by-decoration HEAD refs/remotes/origin/main", state.BuildHistoryParams_FocusOnCurrentBranchMode("refs/remotes/origin/main")));
        }

        [Theory]
        [InlineData(HistoryShowFlags.Reflog,
            "--date-order --reflog --branches --remotes --tags HEAD", "--date-order HEAD refs/remotes/origin/main",
            TestDisplayName = "BuildHistoryParams_SingleFlags_KeepHistoryOptionsIndependent_Reflog", Label = "")]
        [InlineData(HistoryShowFlags.FirstParentOnly,
            "--date-order --first-parent --branches --remotes --tags HEAD", "--date-order --first-parent HEAD refs/remotes/origin/main",
            TestDisplayName = "BuildHistoryParams_SingleFlags_KeepHistoryOptionsIndependent_FirstParent", Label = "")]
        [InlineData(HistoryShowFlags.SimplifyByDecoration,
            "--date-order --simplify-by-decoration --branches --remotes --tags HEAD", "--date-order --simplify-by-decoration HEAD refs/remotes/origin/main",
            TestDisplayName = "BuildHistoryParams_SingleFlags_KeepHistoryOptionsIndependent_SimplifyByDecoration", Label = "")]
        public void BuildHistoryParams_SingleFlags_KeepHistoryOptionsIndependent(HistoryShowFlags flags, string normalExpected, string focusedExpected)
        {
            var state = new RepositoryUIStates { HistoryShowFlags = flags };

            Assert.Multiple(
                () => Assert.Equal(normalExpected, state.BuildHistoryParams_NormalMode("")),
                () => Assert.Equal(focusedExpected, state.BuildHistoryParams_FocusOnCurrentBranchMode("refs/remotes/origin/main")));
        }

        [Fact]
        public void BuildHistoryParams_IncludedFilters_UsesEachReferenceKindInOrder()
        {
            var state = new RepositoryUIStates
            {
                HistoryFilters =
                [
                    new("refs/heads/main", FilterType.LocalBranch, FilterMode.Included),
                    new("refs/heads/feature", FilterType.LocalBranchFolder, FilterMode.Included),
                    new("refs/remotes/origin/main", FilterType.RemoteBranch, FilterMode.Included),
                    new("refs/remotes/origin/topic", FilterType.RemoteBranchFolder, FilterMode.Included),
                    new("v1", FilterType.Tag, FilterMode.Included),
                ],
            };

            Assert.Equal("--date-order refs/heads/main --branches=feature/* refs/remotes/origin/main --remotes=origin/topic/* refs/tags/v1 ", state.BuildHistoryParams_NormalMode(""));
        }

        [Theory]
        [InlineData(null, false, TestDisplayName = "BuildHistoryParams_ExcludedFilters_GroupScopesAndPreserveInProgressHead_NoOperation", Label = "")]
        [InlineData("MERGE_HEAD", false, TestDisplayName = "BuildHistoryParams_ExcludedFilters_GroupScopesAndPreserveInProgressHead_Merge", Label = "")]
        [InlineData("CHERRY_PICK_HEAD", false, TestDisplayName = "BuildHistoryParams_ExcludedFilters_GroupScopesAndPreserveInProgressHead_CherryPick", Label = "")]
        [InlineData("REVERT_HEAD", false, TestDisplayName = "BuildHistoryParams_ExcludedFilters_GroupScopesAndPreserveInProgressHead_Revert", Label = "")]
        [InlineData("rebase-merge", true, TestDisplayName = "BuildHistoryParams_ExcludedFilters_GroupScopesAndPreserveInProgressHead_RebaseMerge", Label = "")]
        [InlineData("rebase-apply", true, TestDisplayName = "BuildHistoryParams_ExcludedFilters_GroupScopesAndPreserveInProgressHead_RebaseApply", Label = "")]
        public void BuildHistoryParams_ExcludedFilters_GroupScopesAndPreserveInProgressHead(string? marker, bool markerIsDirectory)
        {
            using var directory = new TestDirectory();
            if (marker != null)
            {
                if (markerIsDirectory)
                    directory.CreateDirectory(marker);
                else
                    directory.WriteFile(marker, "operation");
            }

            var state = new RepositoryUIStates
            {
                HistoryFilters =
                [
                    new("v1", FilterType.Tag, FilterMode.Excluded),
                    new("refs/remotes/origin/topic", FilterType.RemoteBranchFolder, FilterMode.Excluded),
                    new("refs/heads/main", FilterType.LocalBranch, FilterMode.Excluded),
                    new("refs/remotes/origin/main", FilterType.RemoteBranch, FilterMode.Excluded),
                    new("refs/heads/topic", FilterType.LocalBranchFolder, FilterMode.Excluded),
                ],
            };
            var expected = "--date-order --exclude=\"main\" --decorate-refs-exclude=\"refs/heads/main\" " +
                "--exclude=\"topic/*\" --decorate-refs-exclude=\"refs/heads/topic/*\" --branches " +
                (marker != null ? "HEAD " : "") +
                "--exclude=\"origin/topic/*\" --decorate-refs-exclude=\"refs/remotes/origin/topic/*\" " +
                "--exclude=\"origin/main\" --decorate-refs-exclude=\"refs/remotes/origin/main\" " +
                "--exclude=origin/HEAD --remotes --exclude=\"v1\" --decorate-refs-exclude=\"refs/tags/v1\" --tags ";

            Assert.Equal(expected, state.BuildHistoryParams_NormalMode(directory.Path));
        }

        [Fact]
        public void AddRecentCommitMessage_NormalizesPromotesAndBoundsHistory()
        {
            var state = new RepositoryUIStates();
            state.AddRecentCommitMessage("  subject\r\nbody  ");
            Assert.Equal(new[] { "subject\nbody" }, state.RecentCommitMessages);

            for (var index = 1; index <= 8; index++)
                state.AddRecentCommitMessage($"message-{index}");
            Assert.Equal(new[]
            {
                "message-8", "message-7", "message-6", "message-5", "message-4", "message-3", "message-2", "message-1", "subject\nbody",
            }, state.RecentCommitMessages);

            state.AddRecentCommitMessage("message-9");
            Assert.Equal(new[]
            {
                "message-9", "message-8", "message-7", "message-6", "message-5", "message-4", "message-3", "message-2", "message-1", "subject\nbody",
            }, state.RecentCommitMessages);

            state.AddRecentCommitMessage("message-10");
            Assert.Equal(new[]
            {
                "message-10", "message-9", "message-8", "message-7", "message-6", "message-5", "message-4", "message-3", "message-2", "message-1",
            }, state.RecentCommitMessages);

            state.AddRecentCommitMessage(" message-3 ");
            string[] promoted = ["message-3", "message-10", "message-9", "message-8", "message-7", "message-6", "message-5", "message-4", "message-2", "message-1"];
            Assert.Equal(promoted, state.RecentCommitMessages);
            state.AddRecentCommitMessage("message-3");
            Assert.Equal(promoted, state.RecentCommitMessages);
        }

        [Fact]
        public void RepositoryUIStates_SaveThenLoad_RoundTripsUserChoicesAndHistory()
        {
            using var directory = new TestDirectory();
            var state = RepositoryUIStates.Load(directory.Path);
            state.HistoryShowFlags = HistoryShowFlags.Reflog | HistoryShowFlags.FirstParentOnly;
            state.AuthorColumnWidth = 173.5;
            state.PreferRebaseInsteadOfMerge = false;
            state.PinnedBranches = ["refs/heads/feature"];
            state.HistoryFilters.Add(new HistoryFilter("v1", FilterType.Tag, FilterMode.Excluded) { IsValid = false });
            state.LastCommitMessage = "summary\nbody";
            state.RecentCommitMessages = ["first", "second"];

            state.Save();
            var loaded = RepositoryUIStates.Load(directory.Path);
            var file = Path.Combine(directory.Path, "sourcegit.uistates");
            using var json = JsonDocument.Parse(File.ReadAllText(file));

            Assert.Multiple(
                () => Assert.Equal(HistoryShowFlags.Reflog | HistoryShowFlags.FirstParentOnly, loaded.HistoryShowFlags),
                () => Assert.Equal(173.5, loaded.AuthorColumnWidth),
                () => Assert.False(loaded.PreferRebaseInsteadOfMerge),
                () => Assert.Equal(new[] { "refs/heads/feature" }, loaded.PinnedBranches),
                () => Assert.Equal(new[] { ("v1", FilterType.Tag, FilterMode.Excluded) }, Filters(loaded)),
                () => Assert.True(loaded.HistoryFilters[0].IsValid),
                () => Assert.Equal("summary\nbody", loaded.LastCommitMessage),
                () => Assert.Equal(new[] { "first", "second" }, loaded.RecentCommitMessages),
                () => Assert.False(json.RootElement.GetProperty("HistoryFilters")[0].TryGetProperty("IsValid", out _)),
                () => Assert.Equal("summary\nbody", json.RootElement.GetProperty("LastCommitMessage").GetString()),
                () => Assert.False(File.Exists(file + ".tmp")));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RepositoryUIStates_Load_MissingOrMalformedContent_UsesDefaults(bool corruptFile)
        {
            using var directory = new TestDirectory();
            if (corruptFile)
                directory.WriteFile("sourcegit.uistates", "{broken json");

            var state = RepositoryUIStates.Load(directory.Path);

            Assert.Multiple(
                () => Assert.True(state.PreferRebaseInsteadOfMerge),
                () => Assert.Equal(HistoryShowFlags.None, state.HistoryShowFlags),
                () => Assert.Empty(state.HistoryFilters),
                () => Assert.Empty(state.RecentCommitMessages));
        }

        [Fact]
        public void RepositorySettings_CustomActions_MoveAndRemovePreserveRelativeOrder()
        {
            var settings = new RepositorySettings();
            var first = settings.AddNewCustomAction();
            Assert.Multiple(
                () => Assert.Equal("Unnamed Action", first.Name),
                () => Assert.Equal(new[] { first }, settings.CustomActions));
            first.Name = "A";
            var second = settings.AddNewCustomAction();
            second.Name = "B";
            var third = settings.AddNewCustomAction();
            third.Name = "C";

            settings.MoveCustomActionUp(second);
            Assert.Equal(new[] { "B", "A", "C" }, settings.CustomActions.Select(action => action.Name));
            settings.MoveCustomActionUp(second);
            Assert.Equal(new[] { "B", "A", "C" }, settings.CustomActions.Select(action => action.Name));

            settings.MoveCustomActionDown(second);
            Assert.Equal(new[] { "A", "B", "C" }, settings.CustomActions.Select(action => action.Name));
            settings.MoveCustomActionDown(third);
            settings.RemoveCustomAction(null!);
            Assert.Equal(new[] { "A", "B", "C" }, settings.CustomActions.Select(action => action.Name));

            settings.RemoveCustomAction(second);
            Assert.Equal(new[] { "A", "C" }, settings.CustomActions.Select(action => action.Name));
        }

        private static (string, FilterType, FilterMode)[] Filters(RepositoryUIStates state) =>
            state.HistoryFilters.Select(filter => (filter.Pattern, filter.Type, filter.Mode)).ToArray();
    }
}
