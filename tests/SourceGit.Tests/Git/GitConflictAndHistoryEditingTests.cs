using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Integration")]
    public class GitConflictAndHistoryEditingTests
    {
        [Theory]
        [InlineData(Models.ConflictReason.BothModified)]
        [InlineData(Models.ConflictReason.BothAdded)]
        [InlineData(Models.ConflictReason.DeletedByThem)]
        [InlineData(Models.ConflictReason.DeletedByUs)]
        public async Task MergeConflict_LocalChanges_ReportsSpecificConflictReason(Models.ConflictReason reason)
        {
            using var repo = new GitRepository();
            await CreateConflict(repo, reason);

            var change = (await new Commands.QueryLocalChanges(repo.Path).GetResultAsync()).Single();

            Assert.Equal("conflict.txt", change.Path);
            Assert.Equal(reason, change.ConflictReason);
            Assert.Equal(Models.ChangeState.None, change.Index);
            Assert.Equal(Models.ChangeState.Conflicted, change.WorkTree);
            Assert.True(change.IsConflicted);
            Assert.NotEmpty(await repo.GitAsync("ls-files", "--unmerged"));
        }

        [Theory]
        [InlineData(false, TestDisplayName = "Checkout_UseMine_ResolvesContentBeforeIndex", Label = "")]
        [InlineData(true, TestDisplayName = "Checkout_UseTheirs_ResolvesContentBeforeIndex", Label = "")]
        public async Task MergeConflict_ChooseSide_ResolvesTextBeforeStaging(bool useTheirs)
        {
            using var repo = new GitRepository();
            await CreateConflict(repo, Models.ConflictReason.BothModified);
            var change = (await new Commands.QueryLocalChanges(repo.Path).GetResultAsync()).Single();
            Assert.Equal(Models.ConflictFileState.UnmergedText, await new Commands.QueryConflictFileState(repo.Path, change).GetResultAsync());
            var checkout = new Commands.Checkout(repo.Path).ForTest();

            Assert.True(useTheirs ? await checkout.UseTheirsAsync(["conflict.txt"]) : await checkout.UseMineAsync(["conflict.txt"]));

            Assert.Equal(useTheirs ? "theirs\n" : "ours\n", repo.ReadFile("conflict.txt"));
            Assert.Equal(Models.ConflictFileState.Resolved, await new Commands.QueryConflictFileState(repo.Path, change).GetResultAsync());
            Assert.True((await new Commands.QueryLocalChanges(repo.Path).GetResultAsync()).Single().IsConflicted);
            Assert.True(await new Commands.Add(repo.Path, repo.CreatePathspec("conflict.txt")).ForTest().ExecAsync());
            Assert.Empty(await repo.GitAsync("ls-files", "--unmerged"));
            Assert.Equal(useTheirs ? "theirs\n" : "ours\n", await repo.GitAsync("show", ":conflict.txt"));
        }

        [Fact]
        public async Task MergeConflict_BinaryFile_ReportsUnmergedBinary()
        {
            using var repo = new GitRepository();
            repo.WriteBytes("conflict.bin", [0, 1, 2]);
            var root = await repo.CommitAsync("Binary root");
            await repo.GitAsync("checkout", "-b", "topic", root);
            repo.WriteBytes("conflict.bin", [0, 3, 4]);
            await repo.CommitAsync("Their binary");
            await repo.GitAsync("checkout", "main");
            repo.WriteBytes("conflict.bin", [0, 5, 6]);
            await repo.CommitAsync("Our binary");

            Assert.False(await new Commands.Merge(repo.Path, "topic", string.Empty, false).ForTest().ExecAsync());
            var change = (await new Commands.QueryLocalChanges(repo.Path).GetResultAsync()).Single();

            Assert.Equal(Models.ConflictReason.BothModified, change.ConflictReason);
            Assert.Equal(Models.ConflictFileState.UnmergedBinary, await new Commands.QueryConflictFileState(repo.Path, change).GetResultAsync());
        }

        [Fact]
        public async Task Merge_FastForwardOnly_AdvancesToTarget()
        {
            using var repo = new GitRepository();
            var root = await repo.CommitAsync("Root");
            await repo.GitAsync("checkout", "-b", "topic", root);
            repo.WriteFile("topic.txt", "topic content\n");
            var topic = await repo.CommitAsync("Topic");
            await repo.GitAsync("checkout", "main");

            Assert.True(await new Commands.Merge(repo.Path, "topic", "--ff-only", false).ForTest().ExecAsync());

            Assert.Equal(topic, await repo.HeadAsync());
            Assert.Equal("main", await new Commands.QueryCurrentBranch(repo.Path).GetResultAsync());
            Assert.Equal("topic content\n", repo.ReadFile("topic.txt"));
        }

        [Fact]
        public async Task Merge_FastForwardOnly_DivergedBranchesAreRejectedWithoutChanges()
        {
            using var repo = new GitRepository();
            var root = await repo.CommitAsync("Root");
            repo.WriteFile("main.txt", "main content\n");
            var main = await repo.CommitAsync("Main work");
            await repo.GitAsync("checkout", "-b", "topic", root);
            repo.WriteFile("topic.txt", "topic content\n");
            await repo.CommitAsync("Topic work");
            await repo.GitAsync("checkout", "main");

            Assert.False(await new Commands.Merge(repo.Path, "topic", "--ff-only", false).ForTest().ExecAsync());

            Assert.Equal(main, await repo.HeadAsync());
            Assert.Equal("main", await new Commands.QueryCurrentBranch(repo.Path).GetResultAsync());
            Assert.Equal(await repo.RevParseAsync($"{main}^{{tree}}"), (await repo.GitAsync("write-tree")).Trim());
            Assert.Equal("main content\n", repo.ReadFile("main.txt"));
            Assert.False(File.Exists(Path.Combine(repo.Path, "topic.txt")));
            Assert.NotEqual(0, (await repo.RunAsync("rev-parse", "--verify", "MERGE_HEAD")).ExitCode);
            Assert.Empty(await repo.GitAsync("status", "--porcelain"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Merge_DivergedIndependentChanges_HonorsAutoCommit(bool autoCommit)
        {
            using var repo = new GitRepository();
            var root = await repo.CommitAsync("Root");
            repo.WriteFile("main.txt", "main content\n");
            var main = await repo.CommitAsync("Main work");
            await repo.GitAsync("checkout", "-b", "topic", root);
            repo.WriteFile("topic.txt", "topic content\n");
            var topic = await repo.CommitAsync("Topic work");
            await repo.GitAsync("checkout", "main");

            Assert.True(await new Commands.Merge(repo.Path, new List<string> { "topic" }, autoCommit, "ort").ForTest().ExecAsync());

            Assert.Equal("main content\n", repo.ReadFile("main.txt"));
            Assert.Equal("topic content\n", repo.ReadFile("topic.txt"));
            var head = await new Commands.QuerySingleCommit(repo.Path, "HEAD").GetResultAsync();
            if (autoCommit)
            {
                Assert.NotEqual(main, head.SHA);
                Assert.Equal(new[] { main, topic }, head.Parents);
                Assert.Empty(await repo.GitAsync("status", "--porcelain"));
            }
            else
            {
                Assert.Equal(main, head.SHA);
                Assert.Equal(topic, await repo.RevParseAsync("MERGE_HEAD"));
                Assert.Equal("topic content\n", await repo.GitAsync("show", ":topic.txt"));
            }
        }

        [Fact]
        public async Task CherryPick_NoCommit_StagesChangesWithoutMovingHead()
        {
            using var repo = new GitRepository();
            var (main, topic) = await CreatePickableCommit(repo);

            Assert.True(await new Commands.CherryPick(repo.Path, topic, true, false, string.Empty).ForTest().ExecAsync());

            Assert.Equal(main, await repo.HeadAsync());
            Assert.Equal("picked content\n", await repo.GitAsync("show", ":picked.txt"));
            Assert.Equal("picked content\n", repo.ReadFile("picked.txt"));
            Assert.Equal("picked.txt", (await repo.GitAsync("diff", "--cached", "--name-only")).Trim());
        }

        [Fact]
        public async Task CherryPick_AutoCommit_AppendsSourceReference()
        {
            using var repo = new GitRepository();
            var (main, topic) = await CreatePickableCommit(repo);

            Assert.True(await new Commands.CherryPick(repo.Path, topic, false, true, string.Empty).ForTest().ExecAsync());

            var head = await new Commands.QuerySingleCommit(repo.Path, "HEAD").GetResultAsync();
            Assert.Equal(new[] { main }, head.Parents);
            Assert.NotEqual(topic, head.SHA);
            Assert.Equal($"Picked subject\n\n(cherry picked from commit {topic})", new Commands.QueryCommitFullMessage(repo.Path, head.SHA).GetResult());
            Assert.Empty(await repo.GitAsync("status", "--porcelain"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Revert_CommitOptions_RestoreOriginalContent(bool autoCommit)
        {
            using var repo = new GitRepository();
            repo.WriteFile("kept.txt", "base\n");
            var root = await repo.CommitAsync("Root");
            repo.WriteFile("added.txt", "to revert\n");
            var changed = await repo.CommitAsync("Add file");

            Assert.True(await new Commands.Revert(repo.Path, changed, autoCommit).ForTest().ExecAsync());

            Assert.False(File.Exists(Path.Combine(repo.Path, "added.txt")));
            Assert.Equal("base\n", repo.ReadFile("kept.txt"));
            Assert.Equal(await repo.RevParseAsync($"{root}^{{tree}}"), (await repo.GitAsync("write-tree")).Trim());
            var head = await new Commands.QuerySingleCommit(repo.Path, "HEAD").GetResultAsync();
            if (autoCommit)
            {
                Assert.NotEqual(changed, head.SHA);
                Assert.Equal(new[] { changed }, head.Parents);
                Assert.Empty(await repo.GitAsync("status", "--porcelain"));
            }
            else
            {
                Assert.Equal(changed, head.SHA);
                Assert.Equal("D\tadded.txt", (await repo.GitAsync("diff", "--cached", "--name-status")).Trim());
            }
        }

        [Fact]
        public async Task AncestryAndPickableCommits_RespectDivergenceAndPatchEquivalence()
        {
            using var repo = new GitRepository();
            var (main, topic) = await CreatePickableCommit(repo);
            var root = await repo.RevParseAsync($"{main}^");

            Assert.Equal(root, await new Commands.MergeBase(repo.Path, main, topic).GetResultAsync());
            Assert.True(await new Commands.IsAncestor(repo.Path, root, main).GetResultAsync());
            Assert.True(await new Commands.IsAncestor(repo.Path, main, main).GetResultAsync());
            Assert.False(await new Commands.IsAncestor(repo.Path, main, root).GetResultAsync());
            Assert.False(await new Commands.IsAncestor(repo.Path, main, topic).GetResultAsync());
            Assert.Empty(await new Commands.MergeBase(repo.Path, main, "missing-test-ref").GetResultAsync());
            Assert.Equal(new[] { topic }, (await new Commands.QueryPickableCommits(repo.Path, main, topic).GetResultAsync()).Select(c => c.SHA));

            await repo.GitAsync("cherry-pick", topic);
            Assert.NotEqual(topic, await repo.HeadAsync());
            Assert.Empty(await new Commands.QueryPickableCommits(repo.Path, "HEAD", topic).GetResultAsync());
        }

        [Fact]
        public async Task Rebase_AutoStash_ReappliesWorkingEditsOntoNewParent()
        {
            using var repo = new GitRepository();
            repo.WriteFile("working.txt", "base\n");
            var root = await repo.CommitAsync("Root");
            repo.WriteFile("main.txt", "local commit\n");
            var previous = await repo.CommitAsync("Local work");
            await repo.GitAsync("checkout", "-b", "topic", root);
            repo.WriteFile("topic.txt", "remote commit\n");
            var topic = await repo.CommitAsync("Topic work");
            await repo.GitAsync("checkout", "main");
            repo.WriteFile("working.txt", "uncommitted edit\n");

            Assert.True(await new Commands.Rebase(repo.Path, "topic", true, true).ForTest().ExecAsync());

            Assert.NotEqual(previous, await repo.HeadAsync());
            Assert.Equal(topic, await repo.RevParseAsync("HEAD^"));
            Assert.Equal("local commit\n", repo.ReadFile("main.txt"));
            Assert.Equal("remote commit\n", repo.ReadFile("topic.txt"));
            Assert.Equal("uncommitted edit\n", repo.ReadFile("working.txt"));
            Assert.Equal("base\n", await repo.GitAsync("show", ":working.txt"));
        }

        [Fact]
        public async Task QueryCommitsForInteractiveRebase_PreservesMultilineMessages()
        {
            using var repo = new GitRepository();
            var root = await repo.CommitAsync("Root");
            var second = await repo.CommitAsync("Second\n\nSecond body");
            var third = await repo.CommitAsync("Third\n\nThird body\n\nTrailer: value");

            var commits = await new Commands.QueryCommitsForInteractiveRebase(repo.Path, root).GetResultAsync();

            Assert.Equal(new[] { third, second }, commits.Select(c => c.Commit.SHA));
            Assert.Equal(new[]
            {
                "Third\n\nThird body\n\nTrailer: value", "Second\n\nSecond body",
            }, commits.Select(c => c.Message.TrimEnd('\r', '\n')));
            Assert.Equal(new[] { second }, commits[0].Commit.Parents);
            Assert.Equal(GitTestEnvironment.UserName, commits[1].Commit.Author.Name);
        }

        private static async Task CreateConflict(GitRepository repo, Models.ConflictReason reason)
        {
            repo.WriteFile("anchor.txt", "anchor\n");
            if (reason != Models.ConflictReason.BothAdded)
                repo.WriteFile("conflict.txt", "base\n");
            var root = await repo.CommitAsync("Conflict base");
            await repo.GitAsync("checkout", "-b", "topic", root);
            if (reason == Models.ConflictReason.DeletedByThem)
                File.Delete(Path.Combine(repo.Path, "conflict.txt"));
            else
                repo.WriteFile("conflict.txt", "theirs\n");
            await repo.CommitAsync("Their change");
            await repo.GitAsync("checkout", "main");
            if (reason == Models.ConflictReason.DeletedByUs)
                File.Delete(Path.Combine(repo.Path, "conflict.txt"));
            else
                repo.WriteFile("conflict.txt", "ours\n");
            await repo.CommitAsync("Our change");
            Assert.False(await new Commands.Merge(repo.Path, "topic", string.Empty, false).ForTest().ExecAsync());
        }

        private static async Task<(string Main, string Topic)> CreatePickableCommit(GitRepository repo)
        {
            var root = await repo.CommitAsync("Root");
            repo.WriteFile("main.txt", "main content\n");
            var main = await repo.CommitAsync("Main work");
            await repo.GitAsync("checkout", "-b", "topic", root);
            repo.WriteFile("picked.txt", "picked content\n");
            var topic = await repo.CommitAsync("Picked subject");
            await repo.GitAsync("checkout", "main");
            return (main, topic);
        }
    }
}
