using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class GitMetadataTests
    {
        [Fact]
        public void ParseDecorators_MixedReferences_SortsAndIdentifiesCurrentHead()
        {
            var commit = new Commit();

            commit.ParseDecorators("tag: refs/tags/v10, refs/remotes/origin/HEAD, refs/heads/topic10, HEAD -> refs/heads/main, refs/remotes/origin/main, refs/heads/topic2, tag: refs/tags/v2, unrelated");

            Assert.Multiple(
                () => Assert.Equal(new[]
                {
                    (DecoratorType.CurrentBranchHead, "main"),
                    (DecoratorType.LocalBranchHead, "topic2"),
                    (DecoratorType.LocalBranchHead, "topic10"),
                    (DecoratorType.RemoteBranchHead, "origin/main"),
                    (DecoratorType.Tag, "v2"),
                    (DecoratorType.Tag, "v10"),
                }, commit.Decorators.Select(d => (d.Type, d.Name))),
                () => Assert.True(commit.IsMerged),
                () => Assert.True(commit.IsCurrentHead));
        }

        [Fact]
        public void ParseDecorators_DetachedHead_UsesCurrentCommitDecoration()
        {
            var commit = new Commit();

            commit.ParseDecorators("HEAD");

            Assert.Multiple(
                () => Assert.Equal(new[] { (DecoratorType.CurrentCommitHead, "HEAD") }, commit.Decorators.Select(d => (d.Type, d.Name))),
                () => Assert.True(commit.IsMerged),
                () => Assert.True(commit.IsCurrentHead));
        }

        [Fact]
        public void ParseDecorators_NoCurrentHead_LeavesCommitUnmerged()
        {
            var commit = new Commit();

            commit.ParseDecorators("tag: refs/tags/v1, refs/heads/topic");

            Assert.Multiple(
                () => Assert.Equal(new[]
                {
                    (DecoratorType.LocalBranchHead, "topic"),
                    (DecoratorType.Tag, "v1"),
                }, commit.Decorators.Select(d => (d.Type, d.Name))),
                () => Assert.False(commit.IsMerged),
                () => Assert.False(commit.IsCurrentHead));
        }

        [Theory]
        [InlineData(DecoratorType.LocalBranchHead, "topic")]
        [InlineData(DecoratorType.RemoteBranchHead, "origin/topic")]
        public void GetFriendlyName_DecoratorPriority_UsesBranchThenTagThenShortSha(DecoratorType branchType, string branchName)
        {
            var commit = new Commit { SHA = "0123456789abcdef0123456789abcdef01234567" };
            commit.Decorators.Add(new Decorator { Type = DecoratorType.Tag, Name = "v1" });
            commit.Decorators.Add(new Decorator { Type = branchType, Name = branchName });

            Assert.Equal(branchName, commit.GetFriendlyName());

            commit.Decorators.RemoveAt(1);
            Assert.Equal("v1", commit.GetFriendlyName());

            commit.Decorators.Clear();
            Assert.Equal("0123456789", commit.GetFriendlyName());
        }

        [Fact]
        public void ParseParents_WhitespaceAndRootCommit_ProducesOnlyRealParents()
        {
            const string first = "1111111111111111111111111111111111111111";
            const string second = "2222222222222222222222222222222222222222";
            var commit = new Commit();

            commit.ParseParents("");
            Assert.Empty(commit.Parents);

            commit.ParseParents($"  {first}   {second}  ");
            Assert.Equal(new[] { first, second }, commit.Parents);
        }

        [Theory]
        [InlineData("Ada±ada@example.org", "Ada", "ada@example.org", "Ada <ada@example.org>")]
        [InlineData("ada@example.org", "", "ada@example.org", " <ada@example.org>")]
        [InlineData("Ada±part±rest", "Ada", "part±rest", "Ada <part±rest>")]
        public void User_ParseIdentity_SplitsOnlyTheFirstSeparator(string input, string name, string email, string display)
        {
            var user = new User(input);

            Assert.Multiple(
                () => Assert.Equal(name, user.Name),
                () => Assert.Equal(email, user.Email),
                () => Assert.Equal(display, user.ToString()));
        }

        [Theory]
        [InlineData("topic2", "topic10", -1)]
        [InlineData("topic02", "topic2", 1)]
        [InlineData("topic9a", "topic9b", -1)]
        [InlineData("A2", "a2", 0)]
        [InlineData("", "a", -1)]
        [InlineData("a", "ab", -1)]
        [InlineData("v2", "va", -1)]
        public void NumericSort_ReferenceNames_UsesDigitRunsAndCaseInsensitiveText(string first, string second, int sign)
        {
            Assert.Multiple(
                () => Assert.Equal(sign, Math.Sign(NumericSort.Compare(first, second))),
                () => Assert.Equal(-sign, Math.Sign(NumericSort.Compare(second, first))));
        }
    }
}
