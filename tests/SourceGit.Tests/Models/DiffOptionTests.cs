using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class DiffOptionTests
    {
        private const string Sha = "1111111111111111111111111111111111111111";
        private const string OtherSha = "2222222222222222222222222222222222222222";
        private const string Sha256 = "1111111111111111111111111111111111111111111111111111111111111111";
        private const string EmptySha1Tree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
        private const string EmptySha256Tree = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";

        [Theory]
        [InlineData(ChangeState.Modified, true, false, "-- \"file.txt\"", "")]
        [InlineData(ChangeState.Added, true, false, "--no-index -- \"/dev/null\" \"file.txt\"", "/dev/null")]
        [InlineData(ChangeState.Untracked, true, false, "--no-index -- \"/dev/null\" \"file.txt\"", "/dev/null")]
        [InlineData(ChangeState.Modified, false, false, "--cached -- \"file.txt\"", "")]
        [InlineData(ChangeState.Modified, false, true, "--cached parent -- \"file.txt\"", "")]
        public void ToString_WorkingCopyModes_EmitsCorrectFlags(ChangeState state, bool unstaged, bool amend, string expected, string originalPath)
        {
            var change = new Change
            {
                Path = "file.txt",
                Index = unstaged ? ChangeState.None : state,
                WorkTree = unstaged ? state : ChangeState.None,
                DataForAmend = amend ? new ChangeDataForAmend { ParentSHA = "parent" } : null!,
            };

            var option = new DiffOption(change, unstaged);

            Assert.Multiple(
                () => Assert.Equal(expected, option.ToString()),
                () => Assert.True(option.IsLocalChange),
                () => Assert.Equal(unstaged, option.IsUnstaged),
                () => Assert.Equal(originalPath, option.OrgPath));
        }

        [Fact]
        public void ToString_RenamedPathWithQuotes_EscapesBothArguments()
        {
            var change = new Change { Path = "new \"name\".txt", OriginalPath = "old \"name\".txt", Index = ChangeState.Renamed };

            var option = new DiffOption(change, false);

            Assert.Equal("--cached -- \"old \\\"name\\\".txt\" \"new \\\"name\\\".txt\"", option.ToString());
        }

        [Theory]
        [InlineData(Sha, true, Sha + "^")]
        [InlineData(Sha, false, EmptySha1Tree)]
        [InlineData(Sha256, false, EmptySha256Tree)]
        public void ToString_CommitRootAndNonRoot_ChoosesParentOrCorrectEmptyTree(string sha, bool hasParent, string baseRevision)
        {
            var commit = new Commit { SHA = sha, Parents = hasParent ? [OtherSha] : [] };

            var option = new DiffOption(commit, new Change { Path = "file.txt" });

            Assert.Multiple(
                () => Assert.Equal($"{baseRevision} {sha} -- \"file.txt\"", option.ToString()),
                () => Assert.Equal(new[] { baseRevision, sha }, option.Revisions),
                () => Assert.False(option.IsLocalChange));
        }

        [Theory]
        [InlineData(Sha, true, Sha + "^")]
        [InlineData(Sha, false, EmptySha1Tree)]
        [InlineData(Sha256, false, EmptySha256Tree)]
        public void ToString_FileHistoryVersion_UsesParentOrEmptyTree(string sha, bool hasParent, string baseRevision)
        {
            var version = Version(sha, "file.txt");
            version.HasParent = hasParent;

            Assert.Equal($"{baseRevision} {sha} -- \"file.txt\"", new DiffOption(version).ToString());
        }

        [Fact]
        public void ToString_FileHistoryRename_UsesBlobSpecsWithoutPathSeparator()
        {
            var renamed = Version(Sha, "new name");
            renamed.Change.OriginalPath = "old name";

            var option = new DiffOption(renamed);

            Assert.Multiple(
                () => Assert.Equal($"{Sha}^:\"old name\" {Sha}:\"new name\" ", option.ToString()),
                () => Assert.Equal("new name", option.Path),
                () => Assert.Equal("old name", option.OrgPath));
        }

        [Theory]
        [InlineData(false, false, "file.txt", "file.txt", Sha + " " + OtherSha + " -- \"file.txt\"")]
        [InlineData(false, false, "old name", "new name", Sha + ":\"old name\" " + OtherSha + ":\"new name\" ")]
        [InlineData(true, false, "old name", "new name", EmptySha1Tree + " " + OtherSha + " -- \"new name\"")]
        [InlineData(false, true, "old name", "new name", Sha + " " + EmptySha1Tree + " -- \"old name\"")]
        public void ToString_FileVersionComparison_SelectsExistingPathOrBlobPair(bool startDeleted, bool endDeleted, string oldPath, string newPath, string expected)
        {
            var start = Version(Sha, oldPath, startDeleted);
            var end = Version(OtherSha, newPath, endDeleted);

            Assert.Equal(expected, new DiffOption(start, end).ToString());
        }

        [Theory]
        [InlineData("", "-R target -- \"file.txt\"")]
        [InlineData("base", "base target -- \"file.txt\"")]
        public void ToString_ExplicitComparison_UsesReverseWhenBaseIsEmpty(string baseRevision, string expected)
        {
            var option = new DiffOption(baseRevision, "target", new Change { Path = "file.txt" });

            Assert.Equal(expected, option.ToString());
        }

        private static FileVersion Version(string sha, string path, bool deleted = false) => new()
        {
            SHA = sha,
            HasParent = true,
            Change = new Change { Path = path, Index = deleted ? ChangeState.Deleted : ChangeState.Modified },
        };
    }
}
