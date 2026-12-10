using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Integration")]
    public class GitStashTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Stash_PushAndApply_RestoresFilesAndHonorsIndexOption(bool restoreIndex)
        {
            using var repo = new GitRepository();
            repo.WriteFile("tracked.txt", "HEAD bytes\n");
            var head = await repo.CommitAsync("Stash base");
            repo.WriteFile("tracked.txt", "index bytes\n");
            await repo.GitAsync("add", "--", "tracked.txt");
            repo.WriteFile("tracked.txt", "worktree bytes\n");
            repo.WriteFile("new café.txt", "untracked bytes\n");
            var command = new Commands.Stash(repo.Path).ForTest();

            Assert.True(await command.PushAsync("stash café\nbody", true, false));
            Assert.Empty(await repo.GitAsync("status", "--porcelain"));
            Assert.Equal("HEAD bytes\n", repo.ReadFile("tracked.txt"));
            Assert.False(File.Exists(Path.Combine(repo.Path, "new café.txt")));
            var stash = (await new Commands.QueryStashes(repo.Path).GetResultAsync()).Single();
            Assert.Equal("stash@{0}", stash.Name);
            Assert.Equal(await repo.RevParseAsync("refs/stash"), stash.SHA);
            Assert.Equal(3, stash.Parents.Count);
            Assert.Equal(head, stash.Parents[0]);
            Assert.Equal(GitTestEnvironment.Timestamp, stash.Time);
            Assert.Equal("On main: stash café\nbody", stash.Message.TrimEnd('\r', '\n'));
            Assert.Equal("index bytes\n", await repo.GitAsync("show", $"{stash.Parents[1]}:tracked.txt"));
            Assert.Equal("untracked bytes\n", await repo.GitAsync("show", $"{stash.Parents[2]}:new café.txt"));

            Assert.True(await command.ApplyAsync(stash.Name, restoreIndex));

            Assert.Equal("worktree bytes\n", repo.ReadFile("tracked.txt"));
            Assert.Equal("untracked bytes\n", repo.ReadFile("new café.txt"));
            Assert.Equal(restoreIndex ? "index bytes\n" : "HEAD bytes\n", await repo.GitAsync("show", ":tracked.txt"));
            var changes = await new Commands.QueryLocalChanges(repo.Path).GetResultAsync();
            var tracked = changes.Single(c => c.Path == "tracked.txt");
            Assert.Equal(restoreIndex ? Models.ChangeState.Modified : Models.ChangeState.None, tracked.Index);
            Assert.Equal(Models.ChangeState.Modified, tracked.WorkTree);
            Assert.Equal(new[] { stash.SHA }, (await new Commands.QueryStashes(repo.Path).GetResultAsync()).Select(s => s.SHA));
        }

        [Fact]
        public async Task Stash_ExcludeUntracked_LeavesUntrackedFilesOutsideStash()
        {
            using var repo = new GitRepository();
            repo.WriteFile("tracked.txt", "base\n");
            await repo.CommitAsync("Base");
            repo.WriteFile("tracked.txt", "changed\n");
            repo.WriteFile("untracked.txt", "leave here\n");
            var command = new Commands.Stash(repo.Path).ForTest();

            Assert.True(await command.PushAsync("tracked only", includeUntracked: false));

            Assert.Equal("base\n", repo.ReadFile("tracked.txt"));
            Assert.Equal("leave here\n", repo.ReadFile("untracked.txt"));
            var stash = (await new Commands.QueryStashes(repo.Path).GetResultAsync()).Single();
            Assert.Equal(2, stash.Parents.Count);
            Assert.NotEqual(0, (await repo.RunAsync("cat-file", "-e", $"{stash.SHA}:untracked.txt")).ExitCode);
        }

        [Fact]
        public async Task Stash_KeepIndex_PreservesStagedChangesAndRemovesUnstagedChanges()
        {
            using var repo = new GitRepository();
            repo.WriteFile("stage.txt", "stage base\n");
            repo.WriteFile("work.txt", "work base\n");
            await repo.CommitAsync("Base");
            repo.WriteFile("stage.txt", "staged bytes\n");
            await repo.GitAsync("add", "--", "stage.txt");
            repo.WriteFile("work.txt", "unstaged bytes\n");

            Assert.True(await new Commands.Stash(repo.Path).ForTest().PushAsync("keep index", false, true));

            Assert.Equal("staged bytes\n", repo.ReadFile("stage.txt"));
            Assert.Equal("staged bytes\n", await repo.GitAsync("show", ":stage.txt"));
            Assert.Equal("work base\n", repo.ReadFile("work.txt"));
            var changes = await new Commands.QueryLocalChanges(repo.Path).GetResultAsync();
            Assert.Equal(new[]
            {
                ("stage.txt", Models.ChangeState.Modified, Models.ChangeState.None),
            }, changes.Select(c => (c.Path, c.Index, c.WorkTree)));
        }

        [Theory]
        [InlineData(false, TestDisplayName = "Stash_SelectedChanges_LeaveUnselectedEdits", Label = "")]
        [InlineData(true, TestDisplayName = "Stash_PathspecFile_LeavesUnselectedEdits", Label = "")]
        public async Task Stash_SelectedPaths_PreserveUnstashedChanges(bool usePathspec)
        {
            using var repo = new GitRepository();
            repo.WriteFile("selected.txt", "selected base\n");
            repo.WriteFile("other.txt", "other base\n");
            await repo.CommitAsync("Base");
            repo.WriteFile("selected.txt", "selected edit\n");
            repo.WriteFile("other.txt", "unselected edit\n");
            repo.WriteFile("selected new.txt", "selected untracked\n");
            var command = new Commands.Stash(repo.Path).ForTest();
            var success = usePathspec
                ? await command.PushAsync("selected", repo.CreatePathspec("selected.txt", "selected new.txt"), false)
                : await command.PushAsync("selected", new List<Models.Change>
                {
                    new() { Path = "selected.txt" }, new() { Path = "selected new.txt" },
                }, false);

            Assert.True(success);
            Assert.Equal("selected base\n", repo.ReadFile("selected.txt"));
            Assert.False(File.Exists(Path.Combine(repo.Path, "selected new.txt")));
            Assert.Equal("unselected edit\n", repo.ReadFile("other.txt"));
            Assert.True(await command.ApplyAsync("stash@{0}", false));
            Assert.Equal("selected edit\n", repo.ReadFile("selected.txt"));
            Assert.Equal("selected untracked\n", repo.ReadFile("selected new.txt"));
            Assert.Equal("unselected edit\n", repo.ReadFile("other.txt"));
        }

        [Fact]
        public async Task Stash_OnlyStaged_LeavesUnstagedChangesAndRestoresIndex()
        {
            using var repo = new GitRepository();
            repo.WriteFile("stage.txt", "stage base\n");
            repo.WriteFile("work.txt", "work base\n");
            await repo.CommitAsync("Base");
            repo.WriteFile("stage.txt", "staged bytes\n");
            await repo.GitAsync("add", "--", "stage.txt");
            repo.WriteFile("work.txt", "unstaged bytes\n");
            var command = new Commands.Stash(repo.Path).ForTest();

            Assert.True(await command.PushOnlyStagedAsync("staged only", false));

            Assert.Equal("stage base\n", repo.ReadFile("stage.txt"));
            Assert.Equal("unstaged bytes\n", repo.ReadFile("work.txt"));
            Assert.Empty(await repo.GitAsync("diff", "--cached", "--name-only"));
            Assert.True(await command.ApplyAsync("stash@{0}", true));
            Assert.Equal("staged bytes\n", await repo.GitAsync("show", ":stage.txt"));
            Assert.Equal("unstaged bytes\n", repo.ReadFile("work.txt"));
        }

        [Fact]
        public async Task Stash_PopDropAndClear_ManageEntriesWithoutUnexpectedRestores()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "base\n");
            await repo.CommitAsync("Base");
            var command = new Commands.Stash(repo.Path).ForTest();
            repo.WriteFile("file.txt", "first stash\n");
            Assert.True(await command.PushAsync("first"));
            repo.WriteFile("file.txt", "second staged snapshot\n");
            await repo.GitAsync("add", "--", "file.txt");
            repo.WriteFile("file.txt", "second stash\n");
            Assert.True(await command.PushAsync("second"));

            var beforeDrop = await new Commands.QueryStashes(repo.Path).GetResultAsync();
            Assert.Equal(new[] { "stash@{0}", "stash@{1}" }, beforeDrop.Select(s => s.Name));
            Assert.True(await command.DropAsync("stash@{1}"));
            Assert.Equal("base\n", repo.ReadFile("file.txt"));
            Assert.Equal(new[] { beforeDrop[0].SHA }, (await new Commands.QueryStashes(repo.Path).GetResultAsync()).Select(s => s.SHA));
            Assert.True(await command.PopAsync("stash@{0}"));
            Assert.Equal("second stash\n", repo.ReadFile("file.txt"));
            Assert.Equal("second staged snapshot\n", await repo.GitAsync("show", ":file.txt"));
            Assert.Empty(await new Commands.QueryStashes(repo.Path).GetResultAsync());

            await repo.GitAsync("reset", "--hard", "HEAD");
            repo.WriteFile("file.txt", "third stash\n");
            Assert.True(await command.PushAsync("third"));
            repo.WriteFile("file.txt", "fourth stash\n");
            Assert.True(await command.PushAsync("fourth"));
            Assert.True(await command.ClearAsync());
            Assert.Empty(await new Commands.QueryStashes(repo.Path).GetResultAsync());
            Assert.Equal("base\n", repo.ReadFile("file.txt"));
            Assert.False(await command.PopAsync("stash@{0}"));
            Assert.Equal("base\n", repo.ReadFile("file.txt"));
        }

        [Fact]
        public async Task Stash_CheckoutBranch_RestoresChangesAtOriginalBase()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "base\n");
            var original = await repo.CommitAsync("Original base");
            repo.WriteFile("file.txt", "stashed bytes\n");
            var command = new Commands.Stash(repo.Path).ForTest();
            Assert.True(await command.PushAsync("branch work"));
            await repo.CommitAsync("Later main commit");

            Assert.True(await command.CheckoutBranchAsync("stash@{0}", "from-stash"));

            Assert.Equal("from-stash", await new Commands.QueryCurrentBranch(repo.Path).GetResultAsync());
            Assert.Equal(original, await repo.HeadAsync());
            Assert.Equal("stashed bytes\n", repo.ReadFile("file.txt"));
            Assert.Empty(await new Commands.QueryStashes(repo.Path).GetResultAsync());
        }

        [Fact]
        public async Task Stash_NoChanges_DoesNotCreateAnEntry()
        {
            using var repo = new GitRepository();
            await repo.CommitAsync("Clean base");

            Assert.True(await new Commands.Stash(repo.Path).ForTest().PushAsync("nothing to store"));
            Assert.Empty(await new Commands.QueryStashes(repo.Path).GetResultAsync());
        }
    }
}
