using System.Text;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Integration")]
    public class GitHistoryTests
    {
        [Fact]
        public async Task QueryCommits_History_ParsesOrderParentsAuthorsAndDecorators()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "first\n");
            var first = await repo.CommitAsync("Initial café", "Alice Example", "alice@example.invalid");
            repo.WriteFile("file.txt", "second\n");
            var second = await repo.CommitAsync("Fix parser alpha", "Bob Example", "bob@example.invalid");
            repo.WriteFile("docs/note.txt", "notes\n");
            await repo.GitAsync("add", "--all");
            var thirdCommit = await GitRepository.RunAtAsync(repo.Path, ["commit", "--quiet", "-m", "Document parser"],
                new Dictionary<string, string>
                {
                    ["GIT_AUTHOR_NAME"] = "Alice Example",
                    ["GIT_AUTHOR_EMAIL"] = "alice@example.invalid",
                    ["GIT_AUTHOR_DATE"] = $"@{GitTestEnvironment.Timestamp + 300} +0000",
                    ["GIT_COMMITTER_DATE"] = $"@{GitTestEnvironment.Timestamp + 3} +0000",
                });
            Assert.True(thirdCommit.ExitCode == 0, thirdCommit.StdErr);
            var third = await repo.HeadAsync();
            await repo.GitAsync("tag", "v1", first);
            await repo.GitAsync("branch", "topic", second);

            var commits = await new Commands.QueryCommits(repo.Path, "-10 --date-order").GetResultAsync();
            Assert.Equal(new[] { third, second, first }, commits.Select(c => c.SHA));
            Assert.Equal(new[] { second }, commits[0].Parents);
            Assert.Equal(new[] { first }, commits[1].Parents);
            Assert.Empty(commits[2].Parents);
            Assert.Equal(new[] { "Document parser", "Fix parser alpha", "Initial café" }, commits.Select(c => c.Subject));
            Assert.Equal(new[]
            {
                ("Alice Example", "alice@example.invalid"), ("Bob Example", "bob@example.invalid"),
                ("Alice Example", "alice@example.invalid"),
            }, commits.Select(c => (c.Author.Name, c.Author.Email)));
            Assert.Equal(new[]
            {
                GitTestEnvironment.Timestamp + 300, GitTestEnvironment.Timestamp + 2, GitTestEnvironment.Timestamp + 1,
            }, commits.Select(c => c.AuthorTime));
            Assert.Equal(new[]
            {
                GitTestEnvironment.Timestamp + 3, GitTestEnvironment.Timestamp + 2, GitTestEnvironment.Timestamp + 1,
            }, commits.Select(c => c.CommitterTime));
            Assert.Equal(new[]
            {
                (GitTestEnvironment.UserName, GitTestEnvironment.UserEmail),
                (GitTestEnvironment.UserName, GitTestEnvironment.UserEmail),
                (GitTestEnvironment.UserName, GitTestEnvironment.UserEmail),
            }, commits.Select(c => (c.Committer.Name, c.Committer.Email)));
            Assert.True(commits[0].IsCurrentHead);
            Assert.Equal(new[] { (Models.DecoratorType.CurrentBranchHead, "main") }, commits[0].Decorators.Select(d => (d.Type, d.Name)));
            Assert.Equal(new[] { (Models.DecoratorType.LocalBranchHead, "topic") }, commits[1].Decorators.Select(d => (d.Type, d.Name)));
            Assert.Equal(new[] { (Models.DecoratorType.Tag, "v1") }, commits[2].Decorators.Select(d => (d.Type, d.Name)));

            var authors = await new Commands.QueryAuthors(repo.Path).GetResultAsync();
            Assert.Equal(
                new[]
                {
                    ("Alice Example", "alice@example.invalid"), ("Bob Example", "bob@example.invalid"),
                }.OrderBy(a => a.Item1, StringComparer.Ordinal).ThenBy(a => a.Item2, StringComparer.Ordinal),
                authors.Select(a => (a.Name, a.Email))
                    .OrderBy(a => a.Name, StringComparer.Ordinal).ThenBy(a => a.Email, StringComparer.Ordinal));
        }

        [Fact]
        public async Task QueryCurrentBranchCommitHashes_InclusiveTimestamp_FiltersAtBoundary()
        {
            using var repo = new GitRepository();
            var first = await repo.CommitAsync("First");
            var second = await repo.CommitAsync("Second");
            var third = await repo.CommitAsync("Third");

            Assert.Equal(
                new[] { first, second, third }.Order(StringComparer.Ordinal),
                (await new Commands.QueryCurrentBranchCommitHashes(repo.Path, GitTestEnvironment.Timestamp + 1).GetResultAsync())
                    .Order(StringComparer.Ordinal));
            Assert.Equal(
                new[] { second, third }.Order(StringComparer.Ordinal),
                (await new Commands.QueryCurrentBranchCommitHashes(repo.Path, GitTestEnvironment.Timestamp + 2).GetResultAsync())
                    .Order(StringComparer.Ordinal));
            Assert.Empty(await new Commands.QueryCurrentBranchCommitHashes(repo.Path, GitTestEnvironment.Timestamp + 4).GetResultAsync());
        }

        [Theory]
        [InlineData(Models.CommitSearchMethod.ByAuthor, "bOb", "second", TestDisplayName = "QueryCommits_ByAuthor_MatchesCaseInsensitively", Label = "")]
        [InlineData(Models.CommitSearchMethod.ByMessage, "PARSER alpha", "second", TestDisplayName = "QueryCommits_ByMessage_RequiresEveryWord", Label = "")]
        [InlineData(Models.CommitSearchMethod.ByPath, "docs/readme.txt", "third", TestDisplayName = "QueryCommits_ByPath_FiltersTouchedFiles", Label = "")]
        [InlineData(Models.CommitSearchMethod.ByContent, "needle-[0-9]+", "second", TestDisplayName = "QueryCommits_ByContent_FiltersChangedLines", Label = "")]
        public async Task QueryCommits_SearchMethods_ApplyDistinctFilters(Models.CommitSearchMethod method, string filter, string expected)
        {
            using var repo = new GitRepository();
            repo.WriteFile("src/module.txt", "base\n");
            await repo.CommitAsync("Initial module", "Alice Example", "alice@example.invalid");
            repo.WriteFile("src/module.txt", "needle-42\n");
            var second = await repo.CommitAsync("Fix parser alpha", "Bob Example", "bob@example.invalid");
            repo.WriteFile("docs/readme.txt", "notes\n");
            var third = await repo.CommitAsync("Fix parser beta", "Alice Example", "alice@example.invalid");

            var commits = await new Commands.QueryCommits(repo.Path, filter, method, onlyCurrentBranch: true).GetResultAsync();

            Assert.Equal(new[] { expected == "second" ? second : third }, commits.Select(c => c.SHA));
        }

        [Fact]
        public async Task QueryCommits_AllBranches_IncludesUnmergedSideHistory()
        {
            using var repo = new GitRepository();
            var first = await repo.CommitAsync("Common starting point");
            var main = await repo.CommitAsync("Search target on main");
            await repo.GitAsync("checkout", "-b", "topic", first);
            var side = await repo.CommitAsync("Search target on topic");
            await repo.GitAsync("checkout", "main");

            var current = await new Commands.QueryCommits(repo.Path, "Search target", Models.CommitSearchMethod.ByMessage, true).GetResultAsync();
            var all = await new Commands.QueryCommits(repo.Path, "Search target", Models.CommitSearchMethod.ByMessage, false).GetResultAsync();

            Assert.Equal(new[] { main }, current.Select(c => c.SHA));
            Assert.Equal(new[] { main, side }.Order(StringComparer.Ordinal), all.Select(c => c.SHA).Order(StringComparer.Ordinal));
        }

        [Fact]
        public async Task RevisionLookups_CommitBlobAndMissingRef_ReturnDistinctResults()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "stored\n");
            var commit = await repo.CommitAsync("Stored subject\n\nStored body");
            var blob = await repo.RevParseAsync("HEAD:file.txt");

            var single = new Commands.QuerySingleCommit(repo.Path, commit).GetResult();
            Assert.Equal(commit, single.SHA);
            Assert.Equal("Stored subject", single.Subject);
            Assert.Empty(single.Parents);
            Assert.Equal(GitTestEnvironment.UserEmail, single.Author.Email);
            Assert.Equal(GitTestEnvironment.Timestamp + 1, single.CommitterTime);
            Assert.Equal("Stored subject\n\nStored body", await new Commands.QueryCommitFullMessage(repo.Path, commit).GetResultAsync());
            Assert.Equal(commit, new Commands.QueryRevisionByRefName(repo.Path, "main").GetResult());
            Assert.True(await new Commands.IsCommitSHA(repo.Path, commit).GetResultAsync());
            Assert.False(await new Commands.IsCommitSHA(repo.Path, blob).GetResultAsync());
            Assert.False(await new Commands.IsCommitSHA(repo.Path, "missing-test-ref").GetResultAsync());
            Assert.Null(await new Commands.QuerySingleCommit(repo.Path, "missing-test-ref").GetResultAsync());
            Assert.Null(await new Commands.QueryRevisionByRefName(repo.Path, "missing-test-ref").GetResultAsync());
            Assert.Empty(new Commands.QueryCommitFullMessage(repo.Path, "missing-test-ref").GetResult());
        }

        [Fact]
        public async Task QueryFileHistory_RenamedFile_FollowsOriginalPathAndSortsChanges()
        {
            using var repo = new GitRepository();
            repo.WriteFile("original name.txt", "line 1\nline 2\nline 3\nline 4\nline 5\n");
            var first = await repo.CommitAsync("Add original");
            await repo.GitAsync("mv", "original name.txt", "renamed café.txt");
            var second = await repo.CommitAsync("Rename file");
            repo.WriteFile("renamed café.txt", "line 1\nchanged\nline 3\nline 4\nline 5\n");
            repo.WriteFile("file10.txt", "ten\n");
            repo.WriteFile("file2.txt", "two\n");
            var third = await repo.CommitAsync("Modify renamed file");

            var history = await new Commands.QueryFileHistory(repo.Path, "renamed café.txt", third).GetResultAsync();
            Assert.Equal(new[] { third, second, first }, history.Select(v => v.SHA));
            Assert.Equal(new[]
            {
                Models.ChangeState.Modified, Models.ChangeState.Renamed, Models.ChangeState.Added,
            }, history.Select(v => v.Change.Index));
            Assert.Equal("original name.txt", history[1].OriginalPath);
            Assert.Equal("renamed café.txt", history[1].Path);
            Assert.Equal(new[] { true, true, false }, history.Select(v => v.HasParent));
            Assert.Empty(await new Commands.QueryFileHistory(repo.Path, "missing.txt", third).GetResultAsync());

            var changes = await new Commands.CompareRevisions(repo.Path, first, third).ReadAsync();
            Assert.Equal(new[] { "file2.txt", "file10.txt", "renamed café.txt" }, changes.Select(c => c.Path));
            Assert.Equal(Models.ChangeState.Renamed, changes[^1].Index);
            Assert.Equal("original name.txt", changes[^1].OriginalPath);
            var selected = await new Commands.CompareRevisions(repo.Path, second, third, "renamed café.txt").ReadAsync();
            Assert.Equal(new[] { ("renamed café.txt", Models.ChangeState.Modified) }, selected.Select(c => (c.Path, c.Index)));
        }

        [Fact]
        public async Task RevisionContentQueries_BinaryAndText_ReturnExactStoredBytes()
        {
            using var repo = new GitRepository();
            const string text = "café\n二\n";
            byte[] binary = [0, 1, 2, 255, 13, 10];
            repo.WriteFile("folder/café note.txt", text);
            repo.WriteBytes("blob.bin", binary);
            repo.WriteFile("empty.txt", string.Empty);
            var commit = await repo.CommitAsync("Store text and binary");

            var files = await new Commands.QueryRevisionFileNames(repo.Path, commit).GetResultAsync();
            Assert.Equal(
                new[] { "folder/café note.txt", "blob.bin", "empty.txt" }.Order(StringComparer.Ordinal),
                files.Order(StringComparer.Ordinal));
            var objects = await new Commands.QueryRevisionObjects(repo.Path, commit, string.Empty).GetResultAsync();
            Assert.Equal(
                new[]
                {
                    ("folder", Models.ObjectType.Tree), ("blob.bin", Models.ObjectType.Blob), ("empty.txt", Models.ObjectType.Blob),
                }.OrderBy(o => o.Item1, StringComparer.Ordinal).ThenBy(o => o.Item2),
                objects.Select(o => (o.Path, o.Type)).OrderBy(o => o.Path, StringComparer.Ordinal).ThenBy(o => o.Type));
            Assert.Equal(await repo.RevParseAsync("HEAD:folder"), objects.Single(o => o.Path == "folder").SHA);
            await using var textStream = await Commands.QueryFileContent.RunAsync(repo.Path, commit, "folder/café note.txt");
            Assert.Equal(0, textStream.Position);
            using var textReader = new StreamReader(textStream, Encoding.UTF8, leaveOpen: true);
            Assert.Equal(text, await textReader.ReadToEndAsync(TestContext.Current.CancellationToken));
            await using var binaryStream = await Commands.QueryFileContent.RunAsync(repo.Path, commit, "blob.bin");
            using var copy = new MemoryStream();
            await binaryStream.CopyToAsync(copy, TestContext.Current.CancellationToken);
            Assert.Equal(binary, copy.ToArray());
            Assert.Equal(Encoding.UTF8.GetByteCount(text), await new Commands.QueryFileSize(repo.Path, "folder/café note.txt", commit).GetResultAsync());
            Assert.Equal(0, await new Commands.QueryFileSize(repo.Path, "empty.txt", commit).GetResultAsync());
            Assert.Equal(0, await new Commands.QueryFileSize(repo.Path, "missing.txt", commit).GetResultAsync());
            Assert.True(await new Commands.IsBinary(repo.Path, commit, "blob.bin").GetResultAsync());
            Assert.False(await new Commands.IsBinary(repo.Path, commit, "folder/café note.txt").GetResultAsync());

            var saved = repo.SiblingPath("export/nested/copy.bin");
            await Commands.SaveRevisionFile.RunAsync(repo.Path, commit, "blob.bin", saved);
            Assert.Equal(binary, await File.ReadAllBytesAsync(saved, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task Blame_MultipleAuthors_PreservesLinesAndCommitGroups()
        {
            using var repo = new GitRepository();
            repo.WriteFile("blame.txt", "first\nsecond\nthird\nfourth\n");
            var first = await repo.CommitAsync("Original lines", "Alice Example", "alice@example.invalid");
            repo.WriteFile("blame.txt", "first\nsecond\nchanged\nfourth\n");
            var second = await repo.CommitAsync("Change third line", "Bob Example", "bob@example.invalid");

            var blame = await new Commands.Blame(repo.Path, "blame.txt", second, false).ReadAsync();

            Assert.False(blame.IsBinary);
            Assert.Equal("first\nsecond\nchanged\nfourth", blame.Content);
            Assert.Equal(new[] { true, false, true, true }, blame.LineInfos.Select(line => line.IsFirstInGroup));
            Assert.Equal(new[] { "Alice Example", "Alice Example", "Bob Example", "Alice Example" }, blame.LineInfos.Select(line => line.Author.Trim()));
            Assert.Equal(new[] { "blame.txt", "blame.txt", "blame.txt", "blame.txt" }, blame.LineInfos.Select(line => line.File));
            Assert.Single(blame.LineInfos.Select(line => line.CommitSHA.Length).Distinct());
            string[] expectedShas = [first, first, second, first];
            for (var index = 0; index < expectedShas.Length; index++)
            {
                Assert.True(blame.LineInfos[index].CommitSHA.Length >= 7);
                Assert.StartsWith(blame.LineInfos[index].CommitSHA, expectedShas[index]);
                Assert.Equal(GitTestEnvironment.Timestamp + (index == 2 ? 2UL : 1UL), blame.LineInfos[index].Timestamp);
            }
        }

        [Theory]
        [InlineData("empty.txt", TestDisplayName = "Blame_EmptyFile_ReturnsNoLines", Label = "")]
        [InlineData("missing.txt", TestDisplayName = "Blame_MissingFile_ReturnsNoLines", Label = "")]
        public async Task Blame_EmptyOrMissingFile_ReturnsNoLines(string file)
        {
            using var repo = new GitRepository();
            repo.WriteFile("empty.txt", string.Empty);
            var commit = await repo.CommitAsync("Empty file");

            var blame = await new Commands.Blame(repo.Path, file, commit, false).ReadAsync();

            Assert.Empty(blame.Content);
            Assert.Empty(blame.LineInfos);
        }
    }
}
