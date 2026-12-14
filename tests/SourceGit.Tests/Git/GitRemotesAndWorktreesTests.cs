using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Integration")]
    public class GitRemotesAndWorktreesTests
    {
        [Fact]
        public async Task Remotes_LocalConfiguration_RoundTripsSortedMetadata()
        {
            using var repo = new GitRepository();
            using var firstRemote = new GitRepository(bare: true);
            using var secondRemote = new GitRepository(bare: true);
            var command = new Commands.Remote(repo.Path).ForTest();
            // Forward slashes keep Windows paths usable as Git URL deletion patterns.
            var firstUrl = firstRemote.Path.Replace(Path.DirectorySeparatorChar, '/');
            var secondUrl = secondRemote.Path.Replace(Path.DirectorySeparatorChar, '/');

            Assert.True(await command.AddAsync("zeta", firstUrl));
            Assert.True(await command.AddAsync("alpha", secondUrl));
            Assert.False(await command.AddAsync("alpha", firstUrl));
            Assert.True(await command.SetURLAsync("alpha", firstUrl, false, true));
            await repo.GitAsync("config", "remote.alpha.sshkey", "inert-test-key");
            await repo.GitAsync("config", "remote.alpha.disableautofetch", "true");
            var remotes = await new Commands.QueryRemotes(repo.Path).GetResultAsync();

            Assert.Equal(new[] { "alpha", "zeta" }, remotes.Select(r => r.Name));
            Assert.Equal(secondUrl, remotes[0].URL);
            Assert.Equal(firstUrl, remotes[0].PushURL);
            Assert.Equal("inert-test-key", remotes[0].PrivateSSHKey);
            Assert.True(remotes[0].DisableAutoFetch);
            Assert.Equal(firstUrl, remotes[1].URL);
            Assert.Null(remotes[1].PushURL);
            Assert.False(remotes[1].DisableAutoFetch);

            Assert.True(await command.RenameAsync("alpha", "beta"));
            Assert.True(await command.SetURLAsync("beta", firstUrl, true, true));
            Assert.True(await command.DeleteAsync("zeta"));
            var remaining = (await new Commands.QueryRemotes(repo.Path).GetResultAsync()).Single();
            Assert.Equal("beta", remaining.Name);
            Assert.Equal(secondUrl, remaining.URL);
            Assert.Null(remaining.PushURL);
            Assert.True(remaining.DisableAutoFetch);
        }

        [Fact]
        public async Task FetchAndPush_LocalBareRemote_UpdateTrackingStateAndTagSelection()
        {
            using var remote = new GitRepository(bare: true);
            using var local = new GitRepository();
            using var peer = new GitRepository();
            local.WriteFile("common.txt", "base\n");
            var original = await local.CommitAsync("Shared base");
            await local.GitAsync("remote", "add", "origin", remote.Path);
            var remoteModel = new Models.Remote { Name = "origin", URL = remote.Path };
            var localBranch = new Models.Branch { Name = "main", FullName = "refs/heads/main", Head = original, IsLocal = true };
            var remoteBranch = new Models.Branch { Name = "main", FullName = "refs/remotes/origin/main", Remote = "origin" };

            Assert.True(await new Commands.Push(local.Path, localBranch, remoteModel, remoteBranch, false, false, true, false, true).ForTest().ExecAsync());
            Assert.Equal(original, await remote.RevParseAsync("refs/heads/main"));
            Assert.Equal("refs/remotes/origin/main", await new Commands.QueryUpstreamOfCurrentBranch(local.Path).GetResultAsync());
            await AttachPeer(peer, remote);
            peer.WriteFile("remote.txt", "remote work\n");
            var remoteHead = await peer.CommitAsync("Remote advance");
            await peer.GitAsync("tag", "remote-tag");
            await peer.GitAsync("push", "origin", "main", "--tags");
            local.WriteFile("local.txt", "local work\n");
            var localHead = await local.CommitAsync("Local advance");

            Assert.True(await new Commands.Fetch(local.Path, remoteModel, noTags: true, force: false).ForTest().ExecAsync());
            Assert.Empty(await new Commands.QueryTags(local.Path).GetResultAsync());
            var branches = await new Commands.QueryBranches(local.Path).GetResultAsync();
            var current = branches.Single(b => b.IsLocal && b.Name == "main");
            Assert.Equal(localHead, current.Head);
            Assert.Equal(new[] { localHead }, current.Ahead);
            Assert.Equal(new[] { remoteHead }, current.Behind);
            Assert.False(current.IsUpstreamGone);
            Assert.Equal(remoteHead, branches.Single(b => !b.IsLocal).Head);
            var status = await new Commands.QueryRepositoryStatus(local.Path).GetResultAsync();
            Assert.Equal((1, 1, false), (status.Ahead, status.Behind, status.HasLocalChanges));
            Assert.True(await new Commands.DoesBranchExistOnRemote(local.Path, remoteModel, remoteBranch).GetResultAsync());
            Assert.False(await new Commands.DoesBranchExistOnRemote(local.Path, remoteModel, new Models.Branch { Name = "missing-test-branch" }).GetResultAsync());
            Assert.True(await new Commands.Fetch(local.Path, remoteModel, noTags: false, force: false).ForTest().ExecAsync());
            Assert.Equal(new[] { ("remote-tag", remoteHead) }, (await new Commands.QueryTags(local.Path).GetResultAsync()).Select(t => (t.Name, t.SHA)));

            var branchCommand = new Commands.Branch(local.Path, "main").ForTest();
            Assert.True(await branchCommand.SetUpstreamAsync(null));
            Assert.Empty(await new Commands.QueryUpstreamOfCurrentBranch(local.Path).GetResultAsync());
            Assert.True(await branchCommand.SetUpstreamAsync(remoteBranch));
            Assert.Equal("refs/remotes/origin/main", await new Commands.QueryUpstreamOfCurrentBranch(local.Path).GetResultAsync());
            await local.GitAsync("update-ref", "-d", "refs/remotes/origin/main");
            Assert.True((await new Commands.QueryBranches(local.Path).GetResultAsync()).Single(b => b.IsLocal).IsUpstreamGone);
        }

        [Fact]
        public async Task Push_StaleLease_ProtectsRemoteAdvanceUntilFetched()
        {
            using var remote = new GitRepository(bare: true);
            using var local = new GitRepository();
            using var peer = new GitRepository();
            await PublishBase(local, remote);
            await AttachPeer(peer, remote);
            local.WriteFile("local.txt", "local work\n");
            var localHead = await local.CommitAsync("Local work");
            peer.WriteFile("peer.txt", "peer work\n");
            var peerHead = await peer.CommitAsync("Peer work");
            await peer.GitAsync("push", "origin", "main");
            var remoteModel = new Models.Remote { Name = "origin", URL = remote.Path };
            var localBranch = new Models.Branch { Name = "main", IsLocal = true };
            var remoteBranch = new Models.Branch { Name = "main", Remote = "origin" };
            var push = new Commands.Push(local.Path, localBranch, remoteModel, remoteBranch, false, false, false, true, true).ForTest();

            Assert.False(await push.ExecAsync());
            Assert.Equal(peerHead, await remote.RevParseAsync("refs/heads/main"));
            Assert.Equal(localHead, await local.HeadAsync());

            Assert.True(await new Commands.Fetch(local.Path, remoteModel).ForTest().ExecAsync());
            Assert.True(await push.ExecAsync());
            Assert.Equal(localHead, await remote.RevParseAsync("refs/heads/main"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Pull_LocalDivergence_HonorsMergeOrRebaseChoice(bool useRebase)
        {
            using var remote = new GitRepository(bare: true);
            using var local = new GitRepository();
            using var peer = new GitRepository();
            await PublishBase(local, remote);
            await AttachPeer(peer, remote);
            local.WriteFile("local.txt", "local work\n");
            var previous = await local.CommitAsync("Local work");
            peer.WriteFile("remote.txt", "remote work\n");
            var upstream = await peer.CommitAsync("Upstream work");
            await peer.GitAsync("push", "origin", "main");
            var remoteModel = new Models.Remote { Name = "origin", URL = remote.Path };
            var remoteBranch = new Models.Branch { Name = "main", Remote = "origin" };

            Assert.True(await new Commands.Pull(local.Path, remoteModel, remoteBranch, useRebase).ForTest().ExecAsync());

            var head = await new Commands.QuerySingleCommit(local.Path, "HEAD").GetResultAsync();
            Assert.NotEqual(previous, head.SHA);
            Assert.Equal(useRebase ? new[] { upstream } : new[] { previous, upstream }, head.Parents);
            Assert.Equal("local work\n", local.ReadFile("local.txt"));
            Assert.Equal("remote work\n", local.ReadFile("remote.txt"));
            Assert.Empty(await local.GitAsync("status", "--porcelain"));
        }

        [Fact]
        public async Task Clone_LocalBareRemote_PreservesContentInSpacedDestination()
        {
            using var remote = new GitRepository(bare: true);
            using var local = new GitRepository();
            await PublishBase(local, remote);
            var expected = await local.HeadAsync();
            var destination = local.SiblingPath("cloned café folder");

            Assert.True(await new Commands.Clone(local.Path, local.RootPath, remote.Path, "cloned café folder", string.Empty, string.Empty).ForTest().ExecAsync());

            var head = await GitRepository.RunAtAsync(destination, ["rev-parse", "HEAD"]);
            Assert.Equal(0, head.ExitCode);
            Assert.Equal(expected, head.StdOut.Trim());
            Assert.Equal("base\n", await File.ReadAllTextAsync(Path.Combine(destination, "common.txt"), TestContext.Current.CancellationToken));
            Assert.Equal(remote.Path, (await new Commands.QueryRemotes(destination).GetResultAsync()).Single().URL);
            Assert.Equal(
                new[] { ("main", true), ("main", false) }
                    .OrderBy(b => b.Item1, StringComparer.Ordinal).ThenBy(b => b.Item2),
                (await new Commands.QueryBranches(destination).GetResultAsync()).Select(b => (b.Name, b.IsLocal))
                    .OrderBy(b => b.Name, StringComparer.Ordinal).ThenBy(b => b.IsLocal));
        }

        [Fact]
        public async Task Worktrees_AddLockRemove_ShareObjectsAndRespectDirtyRemoval()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "base\n");
            var head = await repo.CommitAsync("Worktree base");
            var linked = repo.SiblingPath("linked worktree");
            var command = new Commands.Worktree(repo.Path).ForTest();

            Assert.True(await command.AddAsync(linked, "worktree-branch"));

            var worktrees = await command.ReadAllAsync();
            Assert.Equal(2, worktrees.Count);
            var added = worktrees.Single(w => GitTestCommands.NormalizePath(w.FullPath) == linked);
            Assert.Equal(head, added.Head);
            Assert.Equal("refs/heads/worktree-branch", added.Branch);
            Assert.Equal((false, false, false), (added.IsBare, added.IsDetached, added.IsLocked));
            Assert.Equal(linked, GitTestCommands.NormalizePath((await new Commands.QueryRepositoryRootPath(linked).GetResultAsync()).StdOut));
            var rawGitDir = await GitRepository.RunAtAsync(linked, ["rev-parse", "--absolute-git-dir"]);
            Assert.Equal(0, rawGitDir.ExitCode);
            var gitDir = GitTestCommands.NormalizePath(new Commands.QueryGitDir(linked).GetResult());
            Assert.Equal(GitTestCommands.NormalizePath(rawGitDir.StdOut), gitDir);
            Assert.True(Directory.Exists(gitDir));
            Assert.NotEqual(Path.Combine(repo.Path, ".git"), gitDir);
            Assert.Equal(Path.Combine(repo.Path, ".git"), GitTestCommands.NormalizePath(await new Commands.QueryGitCommonDir(linked).GetResultAsync()));
            var branch = (await new Commands.QueryBranches(repo.Path).GetResultAsync()).Single(b => b.Name == "worktree-branch");
            Assert.Equal(linked, GitTestCommands.NormalizePath(branch.WorktreePath));
            Assert.True(branch.HasWorktree);

            Assert.True(await command.LockAsync(linked));
            Assert.True((await command.ReadAllAsync()).Single(w => GitTestCommands.NormalizePath(w.FullPath) == linked).IsLocked);
            Assert.True(await command.UnlockAsync(linked));
            Assert.False((await command.ReadAllAsync()).Single(w => GitTestCommands.NormalizePath(w.FullPath) == linked).IsLocked);
            await File.WriteAllTextAsync(Path.Combine(linked, "file.txt"), "dirty linked worktree\n", TestContext.Current.CancellationToken);
            Assert.False(await command.RemoveAsync(linked, false));
            Assert.Equal("dirty linked worktree\n", await File.ReadAllTextAsync(Path.Combine(linked, "file.txt"), TestContext.Current.CancellationToken));
            Assert.True(await command.RemoveAsync(linked, true));
            Assert.False(Directory.Exists(linked));
            Assert.Equal(new[] { repo.Path }, (await command.ReadAllAsync()).Select(w => GitTestCommands.NormalizePath(w.FullPath)));
            Assert.Equal("base\n", repo.ReadFile("file.txt"));
        }

        [Fact]
        public async Task Worktrees_ExistingBranch_CannotBeCheckedOutTwice()
        {
            using var repo = new GitRepository();
            var head = await repo.CommitAsync("Root");
            await repo.GitAsync("branch", "topic", head);
            var command = new Commands.Worktree(repo.Path).ForTest();
            var first = repo.SiblingPath("first-linked");
            var second = repo.SiblingPath("second-linked");

            Assert.True(await command.AddWithLocalBranchAsync(first, "topic"));
            Assert.False(await command.AddWithLocalBranchAsync(second, "topic"));

            var worktrees = await command.ReadAllAsync();
            Assert.Equal(2, worktrees.Count);
            Assert.Equal(head, worktrees.Single(w => w.Branch == "refs/heads/topic").Head);
            Assert.DoesNotContain(worktrees, w => GitTestCommands.NormalizePath(w.FullPath) == second);
        }

        [Fact]
        public async Task Worktrees_ReadAll_ParsesBareAndDetachedEntries()
        {
            using var bare = new GitRepository(bare: true);
            var bareEntry = (await new Commands.Worktree(bare.Path).ReadAllAsync()).Single();
            Assert.True(bareEntry.IsBare);
            Assert.Empty(bareEntry.Branch);
            Assert.Empty(bareEntry.Head);

            using var repo = new GitRepository();
            var head = await repo.CommitAsync("Root");
            var detachedPath = repo.SiblingPath("detached-linked");
            await repo.GitAsync("worktree", "add", "--detach", detachedPath, head);

            var detached = (await new Commands.Worktree(repo.Path).ReadAllAsync()).Single(w => w.IsDetached);
            Assert.Equal(head, detached.Head);
            Assert.Empty(detached.Branch);
            Assert.False(detached.IsBare);
            Assert.Equal(detachedPath, GitTestCommands.NormalizePath(detached.FullPath));
        }

        private static async Task PublishBase(GitRepository local, GitRepository remote)
        {
            local.WriteFile("common.txt", "base\n");
            await local.CommitAsync("Shared base");
            await local.GitAsync("remote", "add", "origin", remote.Path);
            await local.GitAsync("push", "--set-upstream", "origin", "main");
        }

        private static async Task AttachPeer(GitRepository peer, GitRepository remote)
        {
            await peer.GitAsync("remote", "add", "origin", remote.Path);
            await peer.GitAsync("fetch", "origin");
            await peer.GitAsync("checkout", "-B", "main", "origin/main");
        }
    }
}
