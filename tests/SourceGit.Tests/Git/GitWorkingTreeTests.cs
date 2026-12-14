using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Integration")]
    public class GitWorkingTreeTests
    {
        [Fact]
        public async Task QueryLocalChanges_MixedStates_PreservesIndexWorktreeAndPaths()
        {
            using var repo = new GitRepository();
            foreach (var name in new[] { "modified.txt", "both.txt", "deleted.txt", "old name.txt", "unchanged.txt" })
                repo.WriteFile(name, $"original {name}\n");
            await repo.CommitAsync("Seed working tree states");

            repo.WriteFile("modified.txt", "modified worktree\n");
            repo.WriteFile("both.txt", "staged version\n");
            repo.WriteFile("added.txt", "new staged file\n");
            await repo.GitAsync("add", "--", "both.txt", "added.txt");
            repo.WriteFile("both.txt", "later working version\n");
            File.Delete(Path.Combine(repo.Path, "deleted.txt"));
            await repo.GitAsync("mv", "old name.txt", "café new name.txt");
            repo.WriteFile("new café file.txt", "untracked content\n");

            var changes = await new Commands.QueryLocalChanges(repo.Path).GetResultAsync();
            Assert.Equal(
                new[]
                {
                    ("modified.txt", "", Models.ChangeState.None, Models.ChangeState.Modified),
                    ("both.txt", "", Models.ChangeState.Modified, Models.ChangeState.Modified),
                    ("deleted.txt", "", Models.ChangeState.None, Models.ChangeState.Deleted),
                    ("café new name.txt", "old name.txt", Models.ChangeState.Renamed, Models.ChangeState.None),
                    ("added.txt", "", Models.ChangeState.Added, Models.ChangeState.None),
                    ("new café file.txt", "", Models.ChangeState.None, Models.ChangeState.Untracked),
                }.OrderBy(c => c.Item1, StringComparer.Ordinal)
                    .ThenBy(c => c.Item2, StringComparer.Ordinal).ThenBy(c => c.Item3).ThenBy(c => c.Item4),
                changes.Select(c => (c.Path, c.OriginalPath, c.Index, c.WorkTree))
                    .OrderBy(c => c.Path, StringComparer.Ordinal)
                    .ThenBy(c => c.OriginalPath, StringComparer.Ordinal).ThenBy(c => c.Index).ThenBy(c => c.WorkTree));
            var tracked = await new Commands.QueryLocalChanges(repo.Path, includeUntracked: false, noOptionalLocks: false).GetResultAsync();
            Assert.Equal(
                new[]
                {
                    "modified.txt", "both.txt", "deleted.txt", "café new name.txt", "added.txt",
                }.Order(StringComparer.Ordinal),
                tracked.Select(c => c.Path).Order(StringComparer.Ordinal));
            Assert.Equal(6, await new Commands.CountLocalChanges(repo.Path, true).GetResultAsync());
            Assert.Equal(5, await new Commands.CountLocalChanges(repo.Path, false).GetResultAsync());
            Assert.True((await new Commands.QueryRepositoryStatus(repo.Path).GetResultAsync()).HasLocalChanges);
        }

        [Fact]
        public async Task AddAndReset_PathspecFile_ChangeOnlySelectedIndexEntries()
        {
            using var repo = new GitRepository();
            repo.WriteFile(".gitignore", "ignored.txt\n");
            repo.WriteFile("space café.txt", "base\n");
            repo.WriteFile("other staged.txt", "other base\n");
            await repo.CommitAsync("Seed selected paths");
            repo.WriteFile("other staged.txt", "unrelated index edit\n");
            await repo.GitAsync("add", "--", "other staged.txt");
            repo.WriteFile("space café.txt", "selected change\n");
            repo.WriteFile("ignored.txt", "explicitly selected ignored file\n");
            repo.WriteFile("unrelated.txt", "leave this untracked\n");
            var pathspec = repo.CreatePathspec("space café.txt", "ignored.txt");

            Assert.True(await new Commands.Add(repo.Path, pathspec).ForTest().ExecAsync());
            Assert.Equal("selected change\n", await repo.GitAsync("show", ":space café.txt"));
            Assert.Equal("explicitly selected ignored file\n", await repo.GitAsync("show", ":ignored.txt"));
            Assert.NotEqual(0, (await repo.RunAsync("ls-files", "--error-unmatch", "--", "unrelated.txt")).ExitCode);

            Assert.True(await new Commands.Reset(repo.Path, pathspec).ForTest().ExecAsync());
            Assert.Equal("other staged.txt", (await repo.GitAsync("diff", "--cached", "--name-only")).Trim());
            Assert.Equal("unrelated index edit\n", await repo.GitAsync("show", ":other staged.txt"));
            Assert.Equal("selected change\n", repo.ReadFile("space café.txt"));
            Assert.Equal("explicitly selected ignored file\n", repo.ReadFile("ignored.txt"));
            Assert.Equal("leave this untracked\n", repo.ReadFile("unrelated.txt"));
        }

        [Fact]
        public async Task DiscardSelected_RestoresIndexVersionAndPreservesUnselectedChanges()
        {
            using var repo = new GitRepository();
            repo.WriteFile("selected.txt", "HEAD version\n");
            repo.WriteFile("untouched.txt", "original\n");
            await repo.CommitAsync("Seed discard");
            repo.WriteFile("selected.txt", "index version\n");
            await repo.GitAsync("add", "--", "selected.txt");
            repo.WriteFile("selected.txt", "worktree version\n");
            repo.WriteFile("untouched.txt", "unselected edit\n");
            repo.WriteFile("untracked.txt", "selected untracked\n");
            var selected = (await new Commands.QueryLocalChanges(repo.Path).GetResultAsync())
                .Where(c => c.Path is "selected.txt" or "untracked.txt").ToList();

            await Commands.Discard.ChangesAsync(repo.Path, selected, null);

            Assert.Equal("index version\n", repo.ReadFile("selected.txt"));
            Assert.Equal("index version\n", await repo.GitAsync("show", ":selected.txt"));
            Assert.Equal("HEAD version\n", await repo.GitAsync("show", "HEAD:selected.txt"));
            Assert.Equal("unselected edit\n", repo.ReadFile("untouched.txt"));
            Assert.False(File.Exists(Path.Combine(repo.Path, "untracked.txt")));
        }

        [Theory]
        [InlineData(true, false, false, TestDisplayName = "DiscardAll_ModifiedOnly_PreservesUntrackedAndIgnored", Label = "")]
        [InlineData(false, true, false, TestDisplayName = "DiscardAll_UntrackedOnly_PreservesModifiedAndIgnored", Label = "")]
        [InlineData(false, false, true, TestDisplayName = "DiscardAll_IgnoredOnly_PreservesModifiedAndUntracked", Label = "")]
        [InlineData(false, true, true, TestDisplayName = "DiscardAll_UntrackedAndIgnored_PreservesModified", Label = "")]
        [InlineData(true, true, true, TestDisplayName = "DiscardAll_AllCategories_RestoresCleanTree", Label = "")]
        [InlineData(false, false, false, TestDisplayName = "DiscardAll_NoCategories_PreservesAllChanges", Label = "")]
        public async Task DiscardAll_SelectionFlags_RespectFileCategories(bool modified, bool untracked, bool ignored)
        {
            using var repo = new GitRepository();
            repo.WriteFile(".gitignore", "ignored.txt\n");
            repo.WriteFile("tracked.txt", "base\n");
            await repo.CommitAsync("Seed discard categories");
            repo.WriteFile("tracked.txt", "index change\n");
            await repo.GitAsync("add", "--", "tracked.txt");
            repo.WriteFile("tracked.txt", "changed\n");
            repo.WriteFile("untracked.txt", "untracked\n");
            repo.WriteFile("ignored.txt", "ignored\n");

            await Commands.Discard.AllAsync(repo.Path, modified, untracked, ignored, null);

            Assert.Equal(modified ? "base\n" : "changed\n", repo.ReadFile("tracked.txt"));
            Assert.Equal(modified ? "base\n" : "index change\n", await repo.GitAsync("show", ":tracked.txt"));
            Assert.Equal(!untracked, File.Exists(Path.Combine(repo.Path, "untracked.txt")));
            Assert.Equal(!ignored, File.Exists(Path.Combine(repo.Path, "ignored.txt")));
            Assert.Equal("ignored.txt\n", repo.ReadFile(".gitignore"));
        }

        [Fact]
        public async Task MoveAndRemove_QuotedPaths_UpdateIndexAndWorkingTree()
        {
            using var repo = new GitRepository();
            repo.WriteFile("old café name.txt", "renamed bytes\n");
            repo.WriteFile("remove me.txt", "deleted bytes\n");
            repo.WriteFile("untouched.txt", "kept bytes\n");
            await repo.CommitAsync("Seed paths");

            Assert.True(await new Commands.Move(repo.Path, "old café name.txt", "new café name.txt", false).ForTest().ExecAsync());
            Assert.True(await new Commands.Remove(repo.Path, ["remove me.txt"]).ForTest().ExecAsync());

            Assert.False(File.Exists(Path.Combine(repo.Path, "old café name.txt")));
            Assert.False(File.Exists(Path.Combine(repo.Path, "remove me.txt")));
            Assert.Equal("renamed bytes\n", repo.ReadFile("new café name.txt"));
            Assert.Equal("kept bytes\n", repo.ReadFile("untouched.txt"));
            var changes = await new Commands.QueryLocalChanges(repo.Path).GetResultAsync();
            Assert.Equal(
                new[]
                {
                    ("new café name.txt", "old café name.txt", Models.ChangeState.Renamed),
                    ("remove me.txt", "", Models.ChangeState.Deleted),
                }.OrderBy(c => c.Item1, StringComparer.Ordinal)
                    .ThenBy(c => c.Item2, StringComparer.Ordinal).ThenBy(c => c.Item3),
                changes.Select(c => (c.Path, c.OriginalPath, c.Index))
                    .OrderBy(c => c.Path, StringComparer.Ordinal)
                    .ThenBy(c => c.OriginalPath, StringComparer.Ordinal).ThenBy(c => c.Index));
        }

        [Fact]
        public async Task Move_ExistingDestination_RequiresForceToOverwrite()
        {
            using var repo = new GitRepository();
            repo.WriteFile("source.txt", "source\n");
            repo.WriteFile("destination.txt", "destination\n");
            await repo.CommitAsync("Seed overwrite");

            Assert.False(await new Commands.Move(repo.Path, "source.txt", "destination.txt", false).ForTest().ExecAsync());
            Assert.Equal("source\n", repo.ReadFile("source.txt"));
            Assert.Equal("destination\n", repo.ReadFile("destination.txt"));

            Assert.True(await new Commands.Move(repo.Path, "source.txt", "destination.txt", true).ForTest().ExecAsync());
            Assert.False(File.Exists(Path.Combine(repo.Path, "source.txt")));
            Assert.Equal("source\n", repo.ReadFile("destination.txt"));
            Assert.Equal("source\n", await repo.GitAsync("show", ":destination.txt"));
        }

        [Fact]
        public async Task AssumeUnchanged_Toggle_UpdatesListAndChangeVisibility()
        {
            using var repo = new GitRepository();
            repo.WriteFile("tracked.txt", "base\n");
            await repo.CommitAsync("Seed assume unchanged");
            repo.WriteFile("tracked.txt", "modified\n");

            Assert.True(await new Commands.AssumeUnchanged(repo.Path, "tracked.txt", true).ForTest().ExecAsync());
            Assert.Equal(new[] { "tracked.txt" }, await new Commands.QueryAssumeUnchangedFiles(repo.Path).GetResultAsync());
            Assert.Empty(await new Commands.QueryLocalChanges(repo.Path).GetResultAsync());

            Assert.True(await new Commands.AssumeUnchanged(repo.Path, "tracked.txt", false).ForTest().ExecAsync());
            Assert.Empty(await new Commands.QueryAssumeUnchangedFiles(repo.Path).GetResultAsync());
            var changes = await new Commands.QueryLocalChanges(repo.Path).GetResultAsync();
            Assert.Equal(new[] { ("tracked.txt", Models.ChangeState.Modified) }, changes.Select(c => (c.Path, c.WorkTree)));
        }
    }
}
