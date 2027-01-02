using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class RefNameTests
    {
        [Theory]
        [InlineData("main")]
        [InlineData("feature/topic")]
        [InlineData("release/v1.2")]
        [InlineData("topic@user")]
        [InlineData("head")]
        [InlineData("feature/naïve")]
        [InlineData("topic.locked")]
        [InlineData("topic/child.LOCK")]
        public void IsValidBranchAndTagName_ValidNames_AcceptsGitReferencePartitions(string name)
        {
            Assert.Multiple(
                () => Assert.True(RefName.IsValidBranchName(name)),
                () => Assert.True(RefName.IsValidTagName(name)));
        }

        [Theory]
        [MemberData(nameof(InvalidNames))]
        public void IsValidBranchAndTagName_InvalidNames_RejectsEachGitRule(string? name)
        {
            Assert.Multiple(
                () => Assert.False(RefName.IsValidBranchName(name!)),
                () => Assert.False(RefName.IsValidTagName(name!)));
        }

        [Fact]
        public void IsValidBranchName_Head_IsReservedOnlyForBranches()
        {
            Assert.Multiple(
                () => Assert.False(RefName.IsValidBranchName("HEAD")),
                () => Assert.True(RefName.IsValidTagName("HEAD")));
        }

        public static IEnumerable<TheoryDataRow<string?>> InvalidNames()
        {
            (string Id, string? Value)[] cases =
            [
                ("Null", null),
                ("Empty", ""),
                ("OptionPrefix", "-main"),
                ("AtSignOnly", "@"),
                ("LeadingSlash", "/main"),
                ("TrailingSlash", "main/"),
                ("RepeatedSlash", "a//b"),
                ("TrailingDot", "main."),
                ("RepeatedDot", "a..b"),
                ("ReflogSyntax", "a@{b"),
                ("HiddenFirstComponent", ".hidden"),
                ("HiddenNestedComponent", "a/.hidden"),
                ("LockSuffix", "a.lock"),
                ("LockDirectory", "a.lock/b"),
                ("Space", "a b"),
                ("Tilde", "a~b"),
                ("Caret", "a^b"),
                ("Colon", "a:b"),
                ("QuestionMark", "a?b"),
                ("Asterisk", "a*b"),
                ("OpeningBracket", "a[b"),
                ("Backslash", "a\\b"),
                ("ControlCharacter", "a\u001fb"),
                ("DeleteCharacter", "a\u007fb"),
            ];

            foreach (var (id, value) in cases)
                yield return new TheoryDataRow<string?>(value)
                {
                    TestDisplayName = $"IsValidBranchAndTagName_InvalidNames_RejectsEachGitRule_{id}",
                    Label = "",
                };
        }
    }
}
