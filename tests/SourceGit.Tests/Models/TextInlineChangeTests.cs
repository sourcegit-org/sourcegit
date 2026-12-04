using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class TextInlineChangeTests
    {
        [Theory]
        [InlineData("", "")]
        [InlineData("unchanged text", "unchanged text")]
        public void Compare_EqualInputs_ReturnsNoChanges(string oldValue, string newValue)
        {
            Assert.Empty(TextInlineChange.Compare(oldValue, newValue));
        }

        [Theory]
        [InlineData("", "new", 0, 0, 0, 3)]
        [InlineData("old", "", 0, 3, 0, 0)]
        [InlineData("left", "left right", 0, 0, 4, 6)]
        [InlineData("left right", "left", 4, 6, 0, 0)]
        public void Compare_InsertionsAndDeletions_ReturnsExactChangedRange(string oldValue, string newValue, int deletedStart, int deletedCount, int addedStart, int addedCount)
        {
            var changes = TextInlineChange.Compare(oldValue, newValue);

            Assert.Equal(new[] { (deletedStart, deletedCount, addedStart, addedCount) }, Ranges(changes));
        }

        [Theory]
        [InlineData("alpha old omega", "alpha new omega", 6, 3, 6, 3)]
        [InlineData("counter1", "counter2", 0, 8, 0, 8)]
        [InlineData("fix 旧名 value", "fix 新名 value", 4, 2, 4, 2)]
        [InlineData("café value", "cafe value", 0, 4, 0, 4)]
        public void Compare_WordReplacement_PreservesUnchangedContextAndUnicodeWords(string oldValue, string newValue, int deletedStart, int deletedCount, int addedStart, int addedCount)
        {
            var changes = TextInlineChange.Compare(oldValue, newValue);

            Assert.Equal(new[] { (deletedStart, deletedCount, addedStart, addedCount) }, Ranges(changes));
        }

        [Fact]
        public void Compare_AdjacentChangedWords_MergesOnlySingleCharacterGap()
        {
            var singleGap = TextInlineChange.Compare("red blue", "green black");
            var doubleGap = TextInlineChange.Compare("red  blue", "green  black");

            Assert.Multiple(
                () => Assert.Equal(new[] { (0, 8, 0, 11) }, Ranges(singleGap)),
                () => Assert.Equal(new[] { (0, 3, 0, 5), (5, 4, 7, 5) }, Ranges(doubleGap)));
        }

        private static (int, int, int, int)[] Ranges(IEnumerable<TextInlineChange> changes) =>
            changes.Select(change => (change.DeletedStart, change.DeletedCount, change.AddedStart, change.AddedCount)).ToArray();
    }
}
