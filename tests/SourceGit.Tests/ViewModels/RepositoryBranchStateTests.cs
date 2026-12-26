using System.ComponentModel;

using Avalonia.Headless.XUnit;

using Xunit;

namespace SourceGit.Tests
{
    public class RepositoryBranchStateTests
    {
        [Theory]
        [Trait("Category", "Unit")]
        [InlineData("Filter", false, TestDisplayName = "RebuildBranchViews_EmptyFilter_PreservesPersistedPins", Label = "")]
        [InlineData("Filter", true, TestDisplayName = "RebuildBranchViews_IncompleteFilter_PreservesPersistedPins", Label = "")]
        [InlineData("SortLocal", false, TestDisplayName = "RebuildBranchViews_EmptyLocalSort_PreservesPersistedPins", Label = "")]
        [InlineData("SortLocal", true, TestDisplayName = "RebuildBranchViews_IncompleteLocalSort_PreservesPersistedPins", Label = "")]
        [InlineData("SortRemote", false, TestDisplayName = "RebuildBranchViews_EmptyRemoteSort_PreservesPersistedPins", Label = "")]
        [InlineData("SortRemote", true, TestDisplayName = "RebuildBranchViews_IncompleteRemoteSort_PreservesPersistedPins", Label = "")]
        public void RebuildBranchViews_EmptyOrIncompleteSnapshot_PreservesPersistedPins(string operation, bool hasLoadedBranch)
        {
            using var directory = new TestDirectory("branch-state");
            var repository = CreateRepository(directory);
            var loaded = LocalBranch("loaded");
            if (hasLoadedBranch)
                repository.Branches.Add(loaded);
            SeedPins(repository, "refs/heads/waiting", "refs/heads/loaded");

            switch (operation)
            {
                case "Filter":
                    repository.Filter = "LOADED";
                    break;
                case "SortLocal":
                    repository.IsSortingLocalBranchByName = false;
                    break;
                case "SortRemote":
                    repository.IsSortingRemoteBranchByName = false;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }

            AssertPins(repository, "refs/heads/waiting", "refs/heads/loaded");
            Assert.Equal(hasLoadedBranch, repository.HasPinnedBranches);
            if (hasLoadedBranch)
            {
                var node = Assert.Single(repository.PinnedBranchTrees);
                Assert.Equal("refs/heads/loaded", node.Path);
                Assert.Same(loaded, node.Backend);
            }
            else
            {
                Assert.Empty(repository.PinnedBranchTrees);
            }
        }

        [Theory]
        [Trait("Category", "Unit")]
        [InlineData(false, TestDisplayName = "TogglePinBranch_EmptySnapshot_PreservesUnloadedPins", Label = "")]
        [InlineData(true, TestDisplayName = "TogglePinBranch_IncompleteSnapshot_PreservesUnloadedPins", Label = "")]
        public void TogglePinBranch_EmptyOrIncompleteSnapshot_ChangesOnlyRequestedPin(bool hasLoadedBranch)
        {
            using var directory = new TestDirectory("branch-state");
            var repository = CreateRepository(directory);
            var loaded = LocalBranch("loaded");
            if (hasLoadedBranch)
                repository.Branches.Add(loaded);
            SeedPins(repository, "refs/heads/waiting");

            repository.TogglePinBranch(loaded);

            AssertPins(repository, "refs/heads/waiting", "refs/heads/loaded");
            Assert.True(repository.IsBranchPinned(loaded));
            Assert.Equal(hasLoadedBranch, repository.HasPinnedBranches);
            Assert.Equal(hasLoadedBranch ? new[] { "refs/heads/loaded" } : Array.Empty<string>(),
                repository.PinnedBranchTrees.Select(node => node.Path));

            repository.TogglePinBranch(loaded);

            AssertPins(repository, "refs/heads/waiting");
            Assert.False(repository.IsBranchPinned(loaded));
            Assert.False(repository.HasPinnedBranches);
            Assert.Empty(repository.PinnedBranchTrees);
        }

        [AvaloniaTheory]
        [Trait("Category", "Headless")]
        [InlineData(false, TestDisplayName = "RefreshBranches_EmptyRepository_PreservesPersistedPins", Label = "")]
        [InlineData(true, TestDisplayName = "RefreshBranches_FailedQuery_PreservesPersistedPins", Label = "")]
        public async Task RefreshBranches_EmptyOrFailedQuery_PreservesPersistedPins(bool failedQuery)
        {
            using var git = new GitRepository();
            using var invalidDirectory = new TestDirectory("not-a-repository");
            var repository = failedQuery
                ? CreateRepository(invalidDirectory)
                : new ViewModels.Repository(false, git.Path, Path.Combine(git.Path, ".git"));
            SeedPins(repository, "refs/heads/first", "refs/heads/second");

            await RefreshBranchesAsync(repository);

            Assert.Empty(repository.Branches);
            Assert.Null(repository.CurrentBranch);
            AssertPins(repository, "refs/heads/first", "refs/heads/second");
            Assert.False(repository.HasPinnedBranches);
            Assert.Empty(repository.PinnedBranchTrees);
        }

        [AvaloniaFact]
        [Trait("Category", "Headless")]
        public async Task RefreshBranches_NonemptySnapshot_PrunesOnlyMissingPinsAndPersistsResult()
        {
            using var git = new GitRepository();
            await git.CommitAsync("Seed branches");
            await git.GitAsync("branch", "feature/pinned");
            var repository = new ViewModels.Repository(false, git.Path, Path.Combine(git.Path, ".git"));
            SeedPins(repository, "refs/heads/main", "refs/heads/feature/pinned", "refs/heads/deleted");
            repository.Filter = "main";

            await RefreshBranchesAsync(repository);

            Assert.Equal(new[] { "refs/heads/feature/pinned", "refs/heads/main" },
                repository.Branches.Select(branch => branch.FullName).OrderBy(name => name, StringComparer.Ordinal));
            Assert.Equal("refs/heads/main", repository.CurrentBranch.FullName);
            AssertPins(repository, "refs/heads/main", "refs/heads/feature/pinned");
            Assert.True(repository.HasPinnedBranches);
            Assert.Equal(new[] { "refs/heads/main" }, repository.PinnedBranchTrees.Select(node => node.Path));

            repository.Filter = "feature";

            AssertPins(repository, "refs/heads/main", "refs/heads/feature/pinned");
            Assert.Equal(new[] { "refs/heads/feature/pinned" }, repository.PinnedBranchTrees.Select(node => node.Path));
        }

        private static ViewModels.Repository CreateRepository(TestDirectory directory) =>
            new(false, directory.Path, directory.CreateDirectory(".git"));

        private static Models.Branch LocalBranch(string name) => new()
        {
            Name = name,
            FullName = $"refs/heads/{name}",
            Head = new string('1', 40),
            IsLocal = true,
        };

        private static void SeedPins(ViewModels.Repository repository, params string[] pins)
        {
            repository.UIStates.PinnedBranches = [.. pins];
            repository.UIStates.Save();
            AssertPins(repository, pins);
        }

        private static void AssertPins(ViewModels.Repository repository, params string[] pins)
        {
            Assert.Equal(pins, repository.UIStates.PinnedBranches);
            Assert.Equal(pins, Models.RepositoryUIStates.Load(repository.GitDir).PinnedBranches);
        }

        private static async Task RefreshBranchesAsync(ViewModels.Repository repository)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            PropertyChangedEventHandler onChanged = (_, args) =>
            {
                if (args.PropertyName == nameof(ViewModels.Repository.PinnedBranchTrees))
                    completion.TrySetResult();
            };
            repository.PropertyChanged += onChanged;
            try
            {
                // Refresh this snapshot without starting repository watchers or timers.
                repository.RefreshBranches();
                await completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }
            finally
            {
                repository.PropertyChanged -= onChanged;
            }
        }
    }
}
