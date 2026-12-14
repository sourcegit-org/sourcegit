using System.Collections.Concurrent;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Integration")]
    public class GitCommandTests
    {
        [Fact]
        public async Task ExecAsync_Success_ReportsCommandAndOutput()
        {
            using var repo = new GitRepository();
            var log = new RecordingLog();
            var command = new Commands.Command
            {
                WorkingDirectory = repo.Path,
                Args = "rev-parse --show-toplevel",
                Editor = Commands.Command.EditorType.None,
                Log = log,
            };

            Assert.True(await command.ExecAsync());

            var lines = log.Lines.ToArray();
            Assert.Equal(3, lines.Length);
            Assert.Equal("$ git rev-parse --show-toplevel\n", lines[0]);
            Assert.Equal(repo.Path, GitTestCommands.NormalizePath(lines[1]));
            Assert.Empty(lines[^1]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ExecAsync_Failure_ReportsErrorAndHonorsRaiseError(bool raiseError)
        {
            using var repo = new GitRepository();
            var log = new RecordingLog();
            var notifications = new ConcurrentQueue<Models.Notification>();
            void OnNotification(Models.Notification notification) => notifications.Enqueue(notification);
            Models.Notification.Raised += OnNotification;
            try
            {
                var command = new Commands.Command
                {
                    WorkingDirectory = repo.Path,
                    Context = "test-command-context",
                    Args = "rev-parse --verify refs/heads/nonexistent-test-branch",
                    Editor = Commands.Command.EditorType.None,
                    RaiseError = raiseError,
                    Log = log,
                };

                Assert.False(await command.ExecAsync());
                Assert.Contains(log.Lines, line => line.Contains("fatal:", StringComparison.Ordinal));
                Assert.Equal(raiseError ? 1 : 0, notifications.Count);
                if (raiseError)
                {
                    var notification = notifications.Single();
                    Assert.Equal("test-command-context", notification.Group);
                    Assert.True(notification.IsError);
                    Assert.Contains("fatal:", notification.Message);
                }
            }
            finally
            {
                Models.Notification.Raised -= OnNotification;
            }
        }

        [Fact]
        public async Task ExecAsync_MissingWorkingDirectory_ReturnsFalse()
        {
            using var directory = new TestDirectory();
            var command = new Commands.Command
            {
                WorkingDirectory = Path.Combine(directory.Path, "does-not-exist"),
                Args = "status --porcelain",
            }.ForTest();

            Assert.False(await command.ExecAsync());
        }

        [Fact]
        public async Task RepositoryQueries_UnbornRepository_ReturnConsistentEmptyState()
        {
            using var directory = new TestDirectory();
            Assert.True(await new Commands.Init(directory.Path, directory.Path).ForTest().ExecAsync());

            var status = await new Commands.QueryRepositoryStatus(directory.Path).GetResultAsync();
            Assert.Equal("main", new Commands.QueryCurrentBranch(directory.Path).GetResult());
            Assert.Equal("main", status.CurrentBranch);
            Assert.False(status.HasLocalChanges);
            Assert.Equal(0, status.Ahead);
            Assert.Equal(0, status.Behind);
            Assert.Empty(await new Commands.QueryLocalChanges(directory.Path).GetResultAsync());
            Assert.Equal(0, await new Commands.CountLocalChanges(directory.Path, true).GetResultAsync());
            Assert.Empty(await new Commands.QueryBranches(directory.Path).GetResultAsync());
            Assert.Empty(await new Commands.QueryTags(directory.Path).GetResultAsync());
            Assert.Empty(await new Commands.QueryStashes(directory.Path).GetResultAsync());
            Assert.Empty(await new Commands.QueryCommits(directory.Path, "-10").GetResultAsync());
        }

        [Fact]
        public async Task RepositoryQueries_NestedDirectory_ResolveOwningPaths()
        {
            using var repo = new GitRepository();
            repo.WriteFile("nested/child/file.txt", "content\n");
            await repo.CommitAsync("Initial file");
            var nested = Path.Combine(repo.Path, "nested", "child");

            var root = new Commands.QueryRepositoryRootPath(nested).GetResult();
            Assert.True(root.IsSuccess);
            Assert.Equal(repo.Path, GitTestCommands.NormalizePath(root.StdOut));
            Assert.Equal(Path.Combine(repo.Path, ".git"), GitTestCommands.NormalizePath(new Commands.QueryGitDir(nested).GetResult()));
            Assert.Equal(Path.Combine(repo.Path, ".git"), GitTestCommands.NormalizePath(await new Commands.QueryGitCommonDir(nested).GetResultAsync()));
        }

        [Fact]
        public async Task RepositoryQueries_NonRepository_ReturnFailureResults()
        {
            using var directory = new TestDirectory();

            var root = await new Commands.QueryRepositoryRootPath(directory.Path).GetResultAsync();
            Assert.False(root.IsSuccess);
            Assert.NotEmpty(root.StdErr);
            Assert.Null(new Commands.QueryGitDir(directory.Path).GetResult());
            Assert.Empty(await new Commands.QueryGitCommonDir(directory.Path).GetResultAsync());
            Assert.Null(await new Commands.QueryRepositoryStatus(directory.Path).GetResultAsync());
            Assert.Equal(0, await new Commands.CountLocalChanges(directory.Path, true).GetResultAsync());
            Assert.False(await new Commands.IsBareRepository(directory.Path).GetResultAsync());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task IsBareRepository_DistinguishesWorkingAndBareRepositories(bool bare)
        {
            using var repo = new GitRepository(bare);
            Assert.Equal(bare, new Commands.IsBareRepository(repo.Path).GetResult());
            Assert.Equal(bare, await new Commands.IsBareRepository(repo.Path).GetResultAsync());
        }

        [Fact]
        public async Task Config_SetReadEmptyAndUnset_PreservesValueSemantics()
        {
            using var repo = new GitRepository();
            var config = new Commands.Config(repo.Path).ForTest();
            const string key = "sourcegittest.value";
            const string value = "left=right with café";

            Assert.True(await config.SetAsync(key, value));
            Assert.Equal(value, config.Get(key));
            Assert.Equal(value, await config.GetAsync(key));
            Assert.Equal(value, config.ReadAll()[key]);
            Assert.Equal(value, (await config.ReadAllAsync())["SOURCEGITTEST.VALUE"]);

            Assert.True(await config.SetAsync(key, string.Empty, allowEmpty: true));
            var emptyValue = await repo.RunAsync("config", "--local", "--get", key);
            Assert.Equal(0, emptyValue.ExitCode);
            Assert.Empty(emptyValue.StdOut.TrimEnd('\r', '\n'));

            Assert.True(await config.SetAsync(key, "  "));
            Assert.Equal(1, (await repo.RunAsync("config", "--local", "--get", key)).ExitCode);
            Assert.False(await config.SetAsync(key, string.Empty));
        }

        private sealed class RecordingLog : Models.ICommandLog
        {
            public ConcurrentQueue<string> Lines { get; } = new();
            public void AppendLine(string line) => Lines.Enqueue(line);
        }
    }
}
