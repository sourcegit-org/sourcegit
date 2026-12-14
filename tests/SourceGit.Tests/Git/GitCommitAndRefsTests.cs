using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Integration")]
    public class GitCommitAndRefsTests
    {
        [Fact]
        public async Task Commit_MultilineMessageAndSignoff_PersistExactMetadata()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "base\n");
            var parent = await repo.CommitAsync("Base");
            repo.WriteFile("file.txt", "committed bytes\n");
            await repo.GitAsync("add", "--", "file.txt");
            var command = new Commands.Commit(repo.Path, "Résumé subject\n\nBody with \"quotes\".\n", true, false, false, false).ForTest();

            Assert.True(await command.RunAsync());

            var head = await repo.HeadAsync();
            var commit = await new Commands.QuerySingleCommit(repo.Path, head).GetResultAsync();
            Assert.NotEqual(parent, commit.SHA);
            Assert.Equal(new[] { parent }, commit.Parents);
            Assert.Equal("Résumé subject", commit.Subject);
            Assert.Equal(GitTestEnvironment.UserName, commit.Author.Name);
            Assert.Equal(GitTestEnvironment.UserEmail, commit.Author.Email);
            Assert.Equal(GitTestEnvironment.Timestamp, commit.AuthorTime);
            Assert.Equal(GitTestEnvironment.Timestamp, commit.CommitterTime);
            Assert.Equal("Résumé subject\n\nBody with \"quotes\".\n\nSigned-off-by: Fixture User <fixture@example.invalid>", new Commands.QueryCommitFullMessage(repo.Path, head).GetResult());
            Assert.Equal("committed bytes\n", await repo.GitAsync("show", "HEAD:file.txt"));
            Assert.Empty(await repo.GitAsync("status", "--porcelain"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Commit_Amend_ReplacesHeadAndHonorsAuthorSelection(bool resetAuthor)
        {
            using var repo = new GitRepository();
            var parent = await repo.CommitAsync("Root");
            repo.WriteFile("amend.txt", "before amend\n");
            var previous = await repo.CommitAsync("Previous message", "Original Author", "original@example.invalid");
            repo.WriteFile("amend.txt", "after amend\n");
            await repo.GitAsync("add", "--", "amend.txt");

            Assert.True(await new Commands.Commit(repo.Path, "Amended message", false, true, true, resetAuthor).ForTest().RunAsync());

            var commit = await new Commands.QuerySingleCommit(repo.Path, "HEAD").GetResultAsync();
            Assert.NotEqual(previous, commit.SHA);
            Assert.Equal(new[] { parent }, commit.Parents);
            Assert.Equal("Amended message", commit.Subject);
            Assert.Equal(resetAuthor ? GitTestEnvironment.UserName : "Original Author", commit.Author.Name);
            Assert.Equal(resetAuthor ? GitTestEnvironment.UserEmail : "original@example.invalid", commit.Author.Email);
            Assert.Equal(resetAuthor ? GitTestEnvironment.Timestamp : GitTestEnvironment.Timestamp + 2, commit.AuthorTime);
            Assert.Equal("after amend\n", await repo.GitAsync("show", "HEAD:amend.txt"));
        }

        [Fact]
        public async Task Commit_EmptyIndex_CreatesAllowedEmptyChild()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "same tree\n");
            var parent = await repo.CommitAsync("Parent");
            var originalTree = await repo.RevParseAsync("HEAD^{tree}");

            Assert.True(await new Commands.Commit(repo.Path, "Empty child", false, false, false, false).ForTest().RunAsync());

            var head = await repo.HeadAsync();
            Assert.NotEqual(parent, head);
            Assert.Equal(parent, await repo.RevParseAsync("HEAD^"));
            Assert.Equal(originalTree, await repo.RevParseAsync("HEAD^{tree}"));
            Assert.Equal("Empty child", new Commands.QueryCommitFullMessage(repo.Path, head).GetResult());
        }

        [Fact]
        public async Task QueryStagedChangesWithAmend_RootCommit_UsesEmptyTreeBase()
        {
            using var repo = new GitRepository();
            repo.WriteFile("root.txt", "root bytes\n");
            await repo.CommitAsync("Root file");

            var changes = new Commands.QueryStagedChangesWithAmend(repo.Path).GetResult();

            Assert.Single(changes);
            Assert.Equal("root.txt", changes[0].Path);
            Assert.Equal(Models.ChangeState.Added, changes[0].Index);
            Assert.Equal("4b825dc642cb6eb9a060e54bf8d69288fbee4904", changes[0].DataForAmend.ParentSHA);
            Assert.Equal("000000", changes[0].DataForAmend.FileMode);
            Assert.Equal(new string('0', 40), changes[0].DataForAmend.ObjectHash);
        }

        [Fact]
        public async Task UpdateIndexInfo_AmendChanges_RestoresParentIndexWithoutChangingWorktree()
        {
            using var repo = new GitRepository();
            repo.WriteFile("modified.txt", "parent modified\n");
            repo.WriteFile("deleted.txt", "parent deleted\n");
            repo.WriteFile("old name.txt", "parent renamed\n");
            repo.WriteFile("untouched.txt", "unchanged\n");
            var parent = await repo.CommitAsync("Parent tree");
            repo.WriteFile("modified.txt", "child modified\n");
            File.Delete(Path.Combine(repo.Path, "deleted.txt"));
            await repo.GitAsync("mv", "old name.txt", "new name.txt");
            repo.WriteFile("added.txt", "child added\n");
            var child = await repo.CommitAsync("Child tree");

            var changes = new Commands.QueryStagedChangesWithAmend(repo.Path).GetResult();
            Assert.Equal(
                new[]
                {
                    ("modified.txt", Models.ChangeState.Modified), ("deleted.txt", Models.ChangeState.Deleted),
                    ("new name.txt", Models.ChangeState.Renamed), ("added.txt", Models.ChangeState.Added),
                }.OrderBy(c => c.Item1, StringComparer.Ordinal).ThenBy(c => c.Item2),
                changes.Select(c => (c.Path, c.Index)).OrderBy(c => c.Path, StringComparer.Ordinal).ThenBy(c => c.Index));
            Assert.True(changes.All(c => c.DataForAmend.ParentSHA == parent));
            Assert.Equal(await repo.RevParseAsync($"{parent}:modified.txt"), changes.Single(c => c.Path == "modified.txt").DataForAmend.ObjectHash);
            Assert.True(await new Commands.UpdateIndexInfo(repo.Path, changes).ExecAsync());

            Assert.Equal(await repo.RevParseAsync($"{parent}^{{tree}}"), (await repo.GitAsync("write-tree")).Trim());
            Assert.Equal(child, await repo.HeadAsync());
            Assert.Equal("child modified\n", repo.ReadFile("modified.txt"));
            Assert.Equal("child added\n", repo.ReadFile("added.txt"));
            Assert.Equal("parent renamed\n", repo.ReadFile("new name.txt"));
            Assert.False(File.Exists(Path.Combine(repo.Path, "old name.txt")));
            Assert.False(File.Exists(Path.Combine(repo.Path, "deleted.txt")));
        }

        [Theory]
        [InlineData("100755", false, TestDisplayName = "AmendUnstage_DeletedExecutable_RestoresParentMode", Label = "")]
        [InlineData("100755", true, TestDisplayName = "AmendUnstage_RenamedExecutable_RestoresParentMode", Label = "")]
        [InlineData("120000", false, TestDisplayName = "AmendUnstage_DeletedSymlink_RestoresParentMode", Label = "")]
        [InlineData("120000", true, TestDisplayName = "AmendUnstage_RenamedSymlink_RestoresParentMode", Label = "")]
        public async Task UpdateIndexInfo_DeletedAndRenamedModes_RestoreParentIndexWithoutChangingWorktree(string mode, bool renamed)
        {
            using var repo = new GitRepository();
            const string originalPath = "original entry";
            const string renamedPath = "renamed entry";
            const string content = "target.txt";
            repo.WriteFile(originalPath, content);
            repo.WriteFile("untouched.txt", "preserved worktree\n");
            await repo.GitAsync("add", "--", "untouched.txt");
            var blob = (await repo.GitAsync("hash-object", "-w", "--", originalPath)).Trim();
            // Index plumbing keeps executable and symlink modes portable without OS symlink privileges.
            await repo.GitAsync("update-index", "--add", "--cacheinfo", $"{mode},{blob},{originalPath}");
            await repo.GitAsync("commit", "--quiet", "-m", "Parent mode");
            var parent = await repo.HeadAsync();

            await repo.GitAsync("update-index", "--force-remove", "--", originalPath);
            File.Delete(Path.Combine(repo.Path, originalPath));
            if (renamed)
            {
                repo.WriteFile(renamedPath, content);
                await repo.GitAsync("update-index", "--add", "--cacheinfo", $"{mode},{blob},{renamedPath}");
            }
            // Commit the prepared index directly; add --all would replace the synthetic symlink mode.
            await repo.GitAsync("commit", "--quiet", "-m", renamed ? "Rename entry" : "Delete entry");
            var child = await repo.HeadAsync();
            var changes = new Commands.QueryStagedChangesWithAmend(repo.Path).GetResult();
            var change = Assert.Single(changes);
            Assert.Equal(renamed ? Models.ChangeState.Renamed : Models.ChangeState.Deleted, change.Index);
            Assert.Equal(renamed ? renamedPath : originalPath, change.Path);

            Assert.True(await new Commands.UpdateIndexInfo(repo.Path, changes).ExecAsync());

            Assert.Equal(await repo.RevParseAsync($"{parent}^{{tree}}"), (await repo.GitAsync("write-tree")).Trim());
            Assert.Equal($"{mode} {blob} 0\t{originalPath}", (await repo.GitAsync("ls-files", "--stage", "--", originalPath)).Trim());
            Assert.Equal(child, await repo.HeadAsync());
            Assert.False(File.Exists(Path.Combine(repo.Path, originalPath)));
            Assert.Equal("preserved worktree\n", repo.ReadFile("untouched.txt"));
            if (renamed)
                Assert.Equal(content, repo.ReadFile(renamedPath));
            else
                Assert.False(File.Exists(Path.Combine(repo.Path, renamedPath)));
        }

        [Fact]
        public async Task UpdateIndexInfo_ModeOnlyAmend_RestoresParentModeWithoutChangingWorktree()
        {
            using var repo = new GitRepository();
            repo.WriteFile("script.sh", "echo preserved\n");
            await repo.GitAsync("add", "--", "script.sh");
            await repo.GitAsync("update-index", "--chmod=+x", "--", "script.sh");
            await repo.GitAsync("commit", "--quiet", "-m", "Executable parent");
            var parent = await repo.HeadAsync();
            await repo.GitAsync("update-index", "--chmod=-x", "--", "script.sh");
            await repo.GitAsync("commit", "--quiet", "-m", "Remove executable mode");
            var child = await repo.HeadAsync();
            var changes = new Commands.QueryStagedChangesWithAmend(repo.Path).GetResult();
            Assert.Equal(Models.ChangeState.Modified, Assert.Single(changes).Index);

            Assert.True(await new Commands.UpdateIndexInfo(repo.Path, changes).ExecAsync());

            Assert.Equal(await repo.RevParseAsync($"{parent}^{{tree}}"), (await repo.GitAsync("write-tree")).Trim());
            Assert.Equal(child, await repo.HeadAsync());
            Assert.Equal("echo preserved\n", repo.ReadFile("script.sh"));
        }

        [Fact]
        public async Task Branches_CreateRenameCheckoutAndDelete_ManageRefs()
        {
            using var repo = new GitRepository();
            var first = await repo.CommitAsync("First");
            var second = await repo.CommitAsync("Second");
            var branch = new Commands.Branch(repo.Path, "topic").ForTest();

            Assert.True(await branch.CreateAsync(first, false));
            Assert.Equal(first, await repo.RevParseAsync("topic"));
            Assert.False(await branch.CreateAsync(second, false));
            Assert.Equal(first, await repo.RevParseAsync("topic"));
            Assert.True(await branch.CreateAsync(second, true));
            Assert.Equal(second, await repo.RevParseAsync("topic"));
            Assert.True(await branch.RenameAsync("feature/renamed"));
            Assert.NotEqual(0, (await repo.RunAsync("show-ref", "--verify", "refs/heads/topic")).ExitCode);
            Assert.True(await new Commands.Checkout(repo.Path).ForTest().BranchAsync("feature/renamed", false));

            var branches = await new Commands.QueryBranches(repo.Path).GetResultAsync();
            Assert.Equal(
                new[]
                {
                    ("main", false, true), ("feature/renamed", true, true),
                }.OrderBy(b => b.Item1, StringComparer.Ordinal).ThenBy(b => b.Item2).ThenBy(b => b.Item3),
                branches.Select(b => (b.Name, b.IsCurrent, b.IsLocal))
                    .OrderBy(b => b.Name, StringComparer.Ordinal).ThenBy(b => b.IsCurrent).ThenBy(b => b.IsLocal));
            Assert.Equal(new[]
            {
                (second, GitTestEnvironment.Timestamp + 2), (second, GitTestEnvironment.Timestamp + 2),
            }, branches.Select(b => (b.Head, b.CommitterDate)));
            Assert.Equal("feature/renamed", await new Commands.QueryCurrentBranch(repo.Path).GetResultAsync());
            var renamed = new Commands.Branch(repo.Path, "feature/renamed").ForTest();
            Assert.False(await renamed.DeleteLocalAsync(false), "Git must preserve the checked-out branch.");
            Assert.True(await new Commands.Checkout(repo.Path).ForTest().BranchAsync("main", false));
            Assert.True(await renamed.DeleteLocalAsync(false));
            Assert.Equal(new[] { "main" }, (await new Commands.QueryBranches(repo.Path).GetResultAsync()).Select(b => b.Name));
        }

        [Fact]
        public async Task Branches_UnmergedDeletion_RequiresForce()
        {
            using var repo = new GitRepository();
            var root = await repo.CommitAsync("Root");
            await repo.GitAsync("checkout", "-b", "unmerged", root);
            repo.WriteFile("topic.txt", "topic only\n");
            var side = await repo.CommitAsync("Unmerged work");
            await repo.GitAsync("checkout", "main");
            var branch = new Commands.Branch(repo.Path, "unmerged").ForTest();

            Assert.False(await branch.DeleteLocalAsync(false));
            Assert.Equal(side, await repo.RevParseAsync("unmerged"));
            Assert.True(await branch.DeleteLocalAsync(true));
            Assert.NotEqual(0, (await repo.RunAsync("show-ref", "--verify", "refs/heads/unmerged")).ExitCode);
        }

        [Fact]
        public async Task Checkout_DetachedCommit_UpdatesStatusAndRefClassification()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "first version\n");
            var first = await repo.CommitAsync("First");
            repo.WriteFile("file.txt", "second version\n");
            await repo.CommitAsync("Second");

            Assert.True(await new Commands.Checkout(repo.Path).ForTest().CommitAsync(first, false));

            Assert.Empty(await new Commands.QueryCurrentBranch(repo.Path).GetResultAsync());
            Assert.Equal($"({first[..10]})", (await new Commands.QueryRepositoryStatus(repo.Path).GetResultAsync()).CurrentBranch);
            var current = (await new Commands.QueryBranches(repo.Path).GetResultAsync()).Single(b => b.IsCurrent);
            Assert.True(current.IsDetachedHead);
            Assert.Equal(first, current.Head);
            Assert.Equal("first version\n", repo.ReadFile("file.txt"));
        }

        [Theory]
        [InlineData(false, TestDisplayName = "Checkout_Branch_DirtyCollisionRequiresForce", Label = "")]
        [InlineData(true, TestDisplayName = "Checkout_Detached_DirtyCollisionRequiresForce", Label = "")]
        public async Task Checkout_DirtyFile_RequiresForceToOverwrite(bool detached)
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "older committed bytes\n");
            var older = await repo.CommitAsync("Older version");
            await repo.GitAsync("branch", "older", older);
            repo.WriteFile("file.txt", "newer committed bytes\n");
            var current = await repo.CommitAsync("Newer version");
            repo.WriteFile("file.txt", "staged local bytes\n");
            await repo.GitAsync("add", "--", "file.txt");
            repo.WriteFile("file.txt", "unstaged local bytes\n");
            var index = (await repo.GitAsync("write-tree")).Trim();
            var checkout = new Commands.Checkout(repo.Path).ForTest();

            Assert.False(detached
                ? await checkout.CommitAsync(older, false)
                : await checkout.BranchAsync("older", false));

            Assert.Equal(current, await repo.HeadAsync());
            Assert.Equal("main", await new Commands.QueryCurrentBranch(repo.Path).GetResultAsync());
            Assert.Equal(index, (await repo.GitAsync("write-tree")).Trim());
            Assert.Equal("staged local bytes\n", await repo.GitAsync("show", ":file.txt"));
            Assert.Equal("unstaged local bytes\n", repo.ReadFile("file.txt"));

            Assert.True(detached
                ? await checkout.CommitAsync(older, true)
                : await checkout.BranchAsync("older", true));

            Assert.Equal(older, await repo.HeadAsync());
            Assert.Equal(detached ? string.Empty : "older", await new Commands.QueryCurrentBranch(repo.Path).GetResultAsync());
            Assert.Equal("older committed bytes\n", await repo.GitAsync("show", ":file.txt"));
            Assert.Equal("older committed bytes\n", repo.ReadFile("file.txt"));
            Assert.Empty(await repo.GitAsync("status", "--porcelain"));
        }

        [Fact]
        public async Task Tags_LightweightAndAnnotated_PreserveTargetsAndMessages()
        {
            using var repo = new GitRepository();
            var first = await repo.CommitAsync("Root subject");
            Assert.True(await new Commands.Tag(repo.Path, "v1").ForTest().AddAsync(first));
            Assert.True(await new Commands.Tag(repo.Path, "v2").ForTest().AddAsync(first, "Release café\n\nBody with = punctuation.", false));
            Assert.True(await new Commands.Tag(repo.Path, "v3").ForTest().AddAsync(first, string.Empty, false));
            var second = await repo.CommitAsync("Later subject");

            Assert.False(await new Commands.Tag(repo.Path, "v1").ForTest().AddAsync(second));
            var tags = await new Commands.QueryTags(repo.Path).GetResultAsync();
            Assert.Equal(new[]
            {
                ("v1", first, false), ("v2", first, true), ("v3", first, true),
            }, tags.Select(t => (t.Name, t.SHA, t.IsAnnotated)));
            Assert.Equal("Release café\n\nBody with = punctuation.", tags[1].Message);
            Assert.Equal(GitTestEnvironment.UserName, tags[1].Creator.Name);
            Assert.Equal(GitTestEnvironment.Timestamp, tags[1].CreatorDate);
            Assert.Null(tags[2].Message);
            var refs = await new Commands.QueryRefsContainsCommit(repo.Path, first).GetResultAsync();
            Assert.Equal(
                new[]
                {
                    (Models.DecoratorType.LocalBranchHead, "main"), (Models.DecoratorType.Tag, "v1"),
                    (Models.DecoratorType.Tag, "v2"), (Models.DecoratorType.Tag, "v3"),
                }.OrderBy(d => d.Item1).ThenBy(d => d.Item2, StringComparer.Ordinal),
                refs.Select(d => (d.Type, d.Name)).OrderBy(d => d.Type).ThenBy(d => d.Name, StringComparer.Ordinal));

            Assert.True(await new Commands.Tag(repo.Path, "v2").ForTest().DeleteAsync());
            Assert.Equal(new[] { "v1", "v3" }, (await new Commands.QueryTags(repo.Path).GetResultAsync()).Select(t => t.Name));
        }
    }
}
