using System.Text;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Integration")]
    public class GitDiffAndPatchTests
    {
        [Fact]
        public async Task Diff_TextChanges_PreserveLineNumbersBytesAndMissingFinalNewline()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "alpha\nold\n");
            await repo.CommitAsync("Diff base");
            repo.WriteFile("file.txt", "alpha\nnew");

            var result = await ReadWorkingDiff(repo, "file.txt");

            Assert.False(result.IsBinary);
            Assert.False(result.IsSubmoduleChange);
            Assert.NotNull(result.TextDiff);
            var text = result.TextDiff;
            Assert.Equal(Models.TextDiffLineType.Indicator, text.Lines[0].Type);
            Assert.Equal(new[]
            {
                (Models.TextDiffLineType.Normal, "alpha", 1, 1),
                (Models.TextDiffLineType.Deleted, "old", 2, 0),
                (Models.TextDiffLineType.Added, "new", 0, 2),
            }, text.Lines.Skip(1).Select(line => (line.Type, line.Content, line.OldLineNumber, line.NewLineNumber)));
            Assert.Equal(1, text.AddedLines);
            Assert.Equal(1, text.DeletedLines);
            Assert.True(text.Lines[^1].NoNewLineEndOfFile);
            Assert.False(text.Lines[^2].NoNewLineEndOfFile);
            Assert.Equal(Encoding.UTF8.GetBytes("new"), text.Lines[^1].RawContent);
            Assert.Equal(await repo.RevParseAsync("HEAD:file.txt"), result.OldHash);
            Assert.Equal((await repo.GitAsync("hash-object", "file.txt")).Trim(), result.NewHash);
        }

        [Theory]
        [InlineData("spaces", TestDisplayName = "Diff_IgnoreWhitespace_SuppressesSpaceOnlyChange", Label = "")]
        [InlineData("blank-lines", TestDisplayName = "Diff_IgnoreWhitespace_SuppressesBlankLineOnlyChange", Label = "")]
        [InlineData("carriage-return", TestDisplayName = "Diff_IgnoreCRAtEOL_SuppressesLineEndingOnlyChange", Label = "")]
        public async Task Diff_WhitespaceOptions_SuppressOnlySelectedChanges(string scenario)
        {
            using var repo = new GitRepository();
            var original = scenario == "blank-lines" ? "alpha\nbeta\n" : "alpha beta\n";
            var changed = scenario switch
            {
                "spaces" => "alpha   beta\n",
                "blank-lines" => "alpha\n\nbeta\n",
                _ => "alpha beta\r\n",
            };
            repo.WriteFile("file.txt", original);
            await repo.CommitAsync("Whitespace base");
            repo.WriteFile("file.txt", changed);

            Assert.NotNull((await ReadWorkingDiff(repo, "file.txt")).TextDiff);
            var ignored = await ReadWorkingDiff(repo, "file.txt", scenario != "carriage-return", scenario == "carriage-return");
            Assert.Null(ignored.TextDiff);

            repo.WriteFile("file.txt", "meaningfully different text\n");
            var meaningful = await ReadWorkingDiff(repo, "file.txt", scenario != "carriage-return", scenario == "carriage-return");
            Assert.Equal(new[] { "meaningfully different text" }, meaningful.TextDiff.Lines.Where(line => line.Type == Models.TextDiffLineType.Added).Select(line => line.Content));
        }

        [Fact]
        public async Task Diff_BinaryFile_SelectsBinaryResult()
        {
            using var repo = new GitRepository();
            repo.WriteBytes("binary.bin", [0, 1, 2]);
            await repo.CommitAsync("Binary base");
            repo.WriteBytes("binary.bin", [0, 3, 4]);

            var result = await ReadWorkingDiff(repo, "binary.bin");

            Assert.True(result.IsBinary);
            Assert.Null(result.TextDiff);
            Assert.Null(result.LFSDiff);
            Assert.Equal(await repo.RevParseAsync("HEAD:binary.bin"), result.OldHash);
        }

        [Fact]
        public async Task Diff_LFSPointerText_ParsesObjectIdsAndSizesWithoutLFSProcess()
        {
            using var repo = new GitRepository();
            var oldOid = new string('1', 64);
            var newOid = new string('2', 64);
            repo.WriteFile("pointer.txt", $"version https://git-lfs.github.com/spec/v1\noid sha256:{oldOid}\nsize 123\n");
            await repo.CommitAsync("Pointer base");
            repo.WriteFile("pointer.txt", $"version https://git-lfs.github.com/spec/v1\noid sha256:{newOid}\nsize 456\n");

            var result = await ReadWorkingDiff(repo, "pointer.txt");

            Assert.False(result.IsBinary);
            Assert.Null(result.TextDiff);
            Assert.Equal(oldOid, result.LFSDiff.Old.Oid);
            Assert.Equal(newOid, result.LFSDiff.New.Oid);
            Assert.Equal(123, result.LFSDiff.Old.Size);
            Assert.Equal(456, result.LFSDiff.New.Size);
        }

        [Fact]
        public async Task Diff_GitlinkChange_SelectsSubmoduleResult()
        {
            using var repo = new GitRepository();
            var first = await repo.CommitAsync("First object");
            var second = await repo.CommitAsync("Second object");
            await repo.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{first},module");
            await repo.GitAsync("commit", "--quiet", "-m", "Add gitlink");
            await repo.GitAsync("update-index", "--cacheinfo", $"160000,{second},module");
            var option = new Models.DiffOption(new Models.Change { Path = "module", Index = Models.ChangeState.Modified }, false);

            var result = await new Commands.Diff(repo.Path, option, 4, false, false).ReadAsync();

            Assert.True(result.IsSubmoduleChange);
            Assert.False(result.IsBinary);
            Assert.Null(result.TextDiff);
            Assert.Equal(first, result.OldHash);
            Assert.Equal(second, result.NewHash);
        }

        [Fact]
        public async Task Diff_NewAndDeletedFiles_PreserveModesAndLineCounts()
        {
            using var repo = new GitRepository();
            repo.WriteFile("deleted.txt", "first\nsecond\n");
            await repo.CommitAsync("Base");
            File.Delete(Path.Combine(repo.Path, "deleted.txt"));
            repo.WriteFile("added.txt", "new line\n");
            await repo.GitAsync("add", "--all");

            var added = await new Commands.Diff(repo.Path,
                new Models.DiffOption(new Models.Change { Path = "added.txt", Index = Models.ChangeState.Added }, false), 4, false, false).ReadAsync();
            var deleted = await new Commands.Diff(repo.Path,
                new Models.DiffOption(new Models.Change { Path = "deleted.txt", Index = Models.ChangeState.Deleted }, false), 4, false, false).ReadAsync();

            Assert.Equal((0, 100644), (added.OldMode, added.NewMode));
            Assert.Equal((100644, 0), (deleted.OldMode, deleted.NewMode));
            Assert.True(added.TextDiff.IsNewOrDeletedFile);
            Assert.True(deleted.TextDiff.IsNewOrDeletedFile);
            Assert.Equal((1, 0), (added.TextDiff.AddedLines, added.TextDiff.DeletedLines));
            Assert.Equal((0, 2), (deleted.TextDiff.AddedLines, deleted.TextDiff.DeletedLines));
        }

        [Fact]
        public async Task Diff_UntrackedFile_ReturnsNewFileContent()
        {
            using var repo = new GitRepository();
            await repo.CommitAsync("Base");
            repo.WriteFile("new café.txt", "untracked text\n");
            var option = new Models.DiffOption(new Models.Change { Path = "new café.txt", WorkTree = Models.ChangeState.Untracked }, true);

            var result = await new Commands.Diff(repo.Path, option, 4, false, false).ReadAsync();

            Assert.Equal(100644, result.NewMode);
            Assert.Equal(0, result.OldMode);
            Assert.Equal(new[] { "untracked text" }, result.TextDiff.Lines.Where(line => line.Type == Models.TextDiffLineType.Added).Select(line => line.Content));
            Assert.Equal(1, result.TextDiff.AddedLines);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task SaveChangesAsPatch_TrackedChanges_ApplyOnlySelectedContent(bool staged)
        {
            using var repo = new GitRepository();
            repo.WriteFile("file café.txt", "one\nbefore\nthree\n");
            repo.WriteFile("unrelated.txt", "unrelated base\n");
            await repo.CommitAsync("Patch base");
            repo.WriteFile("file café.txt", "one\nafter\nthree\n");
            repo.WriteFile("unrelated.txt", "unrelated edit\n");
            if (staged)
                await repo.GitAsync("add", "--all");
            var change = new Models.Change
            {
                Path = "file café.txt",
                Index = staged ? Models.ChangeState.Modified : Models.ChangeState.None,
                WorkTree = staged ? Models.ChangeState.None : Models.ChangeState.Modified,
            };
            var patch = repo.SiblingPath("selected patch.diff");

            Assert.True(await Commands.SaveChangesAsPatch.ProcessLocalChangesAsync(repo.Path, [change], !staged, patch));
            var patchText = await File.ReadAllTextAsync(patch, TestContext.Current.CancellationToken);
            Assert.Contains("-before\n+after", patchText);
            Assert.DoesNotContain("unrelated.txt", patchText);
            await repo.GitAsync("reset", "--hard", "HEAD");
            Assert.True(await new Commands.Apply(repo.Path, patch, false, "nowarn", string.Empty).ForTest().ExecAsync());

            Assert.Equal("one\nafter\nthree\n", repo.ReadFile("file café.txt"));
            Assert.Equal("unrelated base\n", repo.ReadFile("unrelated.txt"));
            Assert.Equal("one\nbefore\nthree\n", await repo.GitAsync("show", ":file café.txt"));
        }

        [Fact]
        public async Task SaveChangesAsPatch_UntrackedThenTrackedChanges_ExportsBothWithoutChangingRepository()
        {
            using var repo = new GitRepository();
            repo.WriteFile("tracked.txt", "tracked base\n");
            repo.WriteFile("unrelated.txt", "unrelated base\n");
            var head = await repo.CommitAsync("Patch base");
            var index = await repo.GitAsync("write-tree");
            repo.WriteFile("new café.txt", "new content\n");
            repo.WriteFile("tracked.txt", "tracked edit\n");
            repo.WriteFile("unrelated.txt", "unrelated edit\n");
            var changes = new List<Models.Change>
            {
                new() { Path = "new café.txt", WorkTree = Models.ChangeState.Untracked },
                new() { Path = "tracked.txt", WorkTree = Models.ChangeState.Modified },
            };
            var patch = repo.SiblingPath("mixed changes.diff");

            Assert.True(await Commands.SaveChangesAsPatch.ProcessLocalChangesAsync(repo.Path, changes, true, patch));

            Assert.Equal(head, await repo.HeadAsync());
            Assert.Equal(index, await repo.GitAsync("write-tree"));
            Assert.Equal("new content\n", repo.ReadFile("new café.txt"));
            Assert.Equal("tracked edit\n", repo.ReadFile("tracked.txt"));
            Assert.Equal("unrelated edit\n", repo.ReadFile("unrelated.txt"));
            await repo.GitAsync("reset", "--hard", "HEAD");
            File.Delete(Path.Combine(repo.Path, "new café.txt"));

            Assert.True(await new Commands.Apply(repo.Path, patch, false, "nowarn", string.Empty).ForTest().ExecAsync());
            Assert.Equal("new content\n", repo.ReadFile("new café.txt"));
            Assert.Equal("tracked edit\n", repo.ReadFile("tracked.txt"));
            Assert.Equal("unrelated base\n", repo.ReadFile("unrelated.txt"));
            Assert.Equal(index, await repo.GitAsync("write-tree"));
            Assert.Equal(head, await repo.HeadAsync());
        }

        [Fact]
        public async Task SaveChangesAsPatch_EmptyUntrackedFile_RecreatesEmptyFile()
        {
            using var repo = new GitRepository();
            var head = await repo.CommitAsync("Patch base");
            repo.WriteFile("empty.txt", string.Empty);
            var change = new Models.Change { Path = "empty.txt", WorkTree = Models.ChangeState.Untracked };
            var patch = repo.SiblingPath("empty file.diff");

            Assert.True(await Commands.SaveChangesAsPatch.ProcessLocalChangesAsync(repo.Path, [change], true, patch));
            File.Delete(Path.Combine(repo.Path, "empty.txt"));
            Assert.True(await new Commands.Apply(repo.Path, patch, false, "nowarn", string.Empty).ForTest().ExecAsync());

            Assert.True(File.Exists(Path.Combine(repo.Path, "empty.txt")));
            Assert.Empty(repo.ReadFile("empty.txt"));
            Assert.Equal(head, await repo.HeadAsync());
            Assert.Empty(await repo.GitAsync("diff", "--cached"));
        }

        [Fact]
        public async Task SaveChangesAsPatch_UntrackedBinaryFile_RecreatesExactBytes()
        {
            using var repo = new GitRepository();
            var head = await repo.CommitAsync("Binary patch base");
            byte[] content = [0, 1, 2, 255, 0, 128, 42, 10];
            repo.WriteBytes("new.bin", content);
            var change = new Models.Change { Path = "new.bin", WorkTree = Models.ChangeState.Untracked };
            var patch = repo.SiblingPath("binary file.diff");

            Assert.True(await Commands.SaveChangesAsPatch.ProcessLocalChangesAsync(repo.Path, [change], true, patch));
            File.Delete(Path.Combine(repo.Path, "new.bin"));
            Assert.True(await new Commands.Apply(repo.Path, patch, false, "nowarn", string.Empty).ForTest().ExecAsync());

            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(repo.Path, "new.bin"), TestContext.Current.CancellationToken));
            Assert.Equal(head, await repo.HeadAsync());
            Assert.Empty(await repo.GitAsync("diff", "--cached"));
        }

        [Fact]
        public async Task SaveChangesAsPatch_MissingUntrackedFile_StopsAfterEarlierPatch()
        {
            using var repo = new GitRepository();
            repo.WriteFile("earlier.txt", "earlier base\n");
            repo.WriteFile("later.txt", "later base\n");
            var head = await repo.CommitAsync("Patch base");
            var index = await repo.GitAsync("write-tree");
            repo.WriteFile("earlier.txt", "earlier edit\n");
            repo.WriteFile("later.txt", "later edit\n");
            var changes = new List<Models.Change>
            {
                new() { Path = "earlier.txt", WorkTree = Models.ChangeState.Modified },
                new() { Path = "missing.txt", WorkTree = Models.ChangeState.Untracked },
                new() { Path = "later.txt", WorkTree = Models.ChangeState.Modified },
            };
            var patch = repo.SiblingPath("missing file.diff");

            Assert.False(await Commands.SaveChangesAsPatch.ProcessLocalChangesAsync(repo.Path, changes, true, patch));

            Assert.Equal("earlier edit\n", repo.ReadFile("earlier.txt"));
            Assert.Equal("later edit\n", repo.ReadFile("later.txt"));
            Assert.Equal(index, await repo.GitAsync("write-tree"));
            Assert.Equal(head, await repo.HeadAsync());
            await repo.GitAsync("reset", "--hard", "HEAD");
            Assert.True(await new Commands.Apply(repo.Path, patch, false, "nowarn", string.Empty).ForTest().ExecAsync());

            Assert.Equal("earlier edit\n", repo.ReadFile("earlier.txt"));
            Assert.Equal("later base\n", repo.ReadFile("later.txt"));
            Assert.False(File.Exists(Path.Combine(repo.Path, "missing.txt")));
            Assert.Equal(index, await repo.GitAsync("write-tree"));
            Assert.Equal(head, await repo.HeadAsync());
        }

        [Fact]
        public async Task SaveChangesAsPatch_RevisionComparison_RecreatesTargetBytes()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "first version\n");
            var first = await repo.CommitAsync("First");
            repo.WriteFile("file.txt", "second version\n");
            var second = await repo.CommitAsync("Second");
            var changes = await new Commands.CompareRevisions(repo.Path, first, second).ReadAsync();
            var patch = repo.SiblingPath("revisions.diff");

            Assert.True(await Commands.SaveChangesAsPatch.ProcessRevisionCompareChangesAsync(repo.Path, changes, first, second, patch));
            await repo.GitAsync("checkout", "--detach", first);
            Assert.True(await new Commands.Apply(repo.Path, patch, false, "nowarn", string.Empty).ForTest().ExecAsync());

            Assert.Equal("second version\n", repo.ReadFile("file.txt"));
            Assert.Equal(first, await repo.HeadAsync());
            Assert.Equal("first version\n", await repo.GitAsync("show", ":file.txt"));
        }

        [Fact]
        public async Task Apply_InvalidPatch_FailsWithoutChangingContent()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "preserved\n");
            var head = await repo.CommitAsync("Base");
            var patch = repo.SiblingPath("invalid.diff");
            await File.WriteAllTextAsync(patch, "This is not a patch.\n", TestContext.Current.CancellationToken);

            Assert.False(await new Commands.Apply(repo.Path, patch, false, "nowarn", string.Empty).ForTest().ExecAsync());

            Assert.Equal("preserved\n", repo.ReadFile("file.txt"));
            Assert.Equal(head, await repo.HeadAsync());
            Assert.Empty(await repo.GitAsync("status", "--porcelain"));
        }

        [Fact]
        public async Task Apply_WhitespaceMismatch_RequiresIgnoreWhitespaceOption()
        {
            using var repo = new GitRepository();
            repo.WriteFile("file.txt", "context  line\nold\nlast\n");
            await repo.CommitAsync("Whitespace context");
            var patch = repo.SiblingPath("whitespace.diff");
            await File.WriteAllTextAsync(patch,
                "diff --git a/file.txt b/file.txt\n--- a/file.txt\n+++ b/file.txt\n@@ -1,3 +1,3 @@\n context line\n-old\n+new\n last\n",
                TestContext.Current.CancellationToken);

            Assert.False(await new Commands.Apply(repo.Path, patch, false, "nowarn", string.Empty).ForTest().ExecAsync());
            Assert.Equal("context  line\nold\nlast\n", repo.ReadFile("file.txt"));
            Assert.True(await new Commands.Apply(repo.Path, patch, true, "nowarn", string.Empty).ForTest().ExecAsync());
            Assert.Equal("context  line\nnew\nlast\n", repo.ReadFile("file.txt"));
        }

        private static Task<Models.DiffResult> ReadWorkingDiff(GitRepository repo, string path,
            bool ignoreWhitespace = false, bool ignoreCR = false) =>
            new Commands.Diff(repo.Path, new Models.DiffOption(new Models.Change
            {
                Path = path,
                WorkTree = Models.ChangeState.Modified,
            }, true), 4, ignoreWhitespace, ignoreCR).ReadAsync();
    }
}
