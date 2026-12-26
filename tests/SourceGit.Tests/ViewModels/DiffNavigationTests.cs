using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class DiffNavigationTests
    {
        [Fact]
        public void TwoSideDiff_PadsUnequalChangesAtEachContextBoundary()
        {
            var diff = SplitFixture();
            var context = new ViewModels.TwoSideTextDiff(Option(), diff);

            Assert.Equal(new[]
            {
                (Models.TextDiffLineType.Indicator, "@@"), (Models.TextDiffLineType.Normal, "before1"),
                (Models.TextDiffLineType.Normal, "before2"), (Models.TextDiffLineType.Deleted, "old1"),
                (Models.TextDiffLineType.Deleted, "old2"), (Models.TextDiffLineType.Normal, "between1"),
                (Models.TextDiffLineType.Normal, "between2"), (Models.TextDiffLineType.None, ""),
                (Models.TextDiffLineType.None, ""), (Models.TextDiffLineType.Normal, "after"),
                (Models.TextDiffLineType.Deleted, "tail1"),
            }, context.Old.Select(x => (x.Type, x.Content)));
            Assert.Equal(new[]
            {
                (Models.TextDiffLineType.Indicator, "@@"), (Models.TextDiffLineType.Normal, "before1"),
                (Models.TextDiffLineType.Normal, "before2"), (Models.TextDiffLineType.Added, "new1"),
                (Models.TextDiffLineType.None, ""), (Models.TextDiffLineType.Normal, "between1"),
                (Models.TextDiffLineType.Normal, "between2"), (Models.TextDiffLineType.Added, "insert1"),
                (Models.TextDiffLineType.Added, "insert2"), (Models.TextDiffLineType.Normal, "after"),
                (Models.TextDiffLineType.None, ""),
            }, context.New.Select(x => (x.Type, x.Content)));
            Assert.Same(diff.Lines[3], context.Old[3]);
            Assert.Same(diff.Lines[5], context.New[3]);
            Assert.Empty(new ViewModels.TwoSideTextDiff(Option(), new Models.TextDiff()).Old);
        }

        [Theory]
        [InlineData(true, 3, 4, 3, 4, TestDisplayName = "TwoSideDiff_MapsSingleSideSelectionToCombinedIndices_OldChanges", Label = "")]
        [InlineData(false, 3, 4, 5, 5, TestDisplayName = "TwoSideDiff_MapsSingleSideSelectionToCombinedIndices_TrailingPadding", Label = "")]
        [InlineData(true, 7, 9, 10, 10, TestDisplayName = "TwoSideDiff_MapsSingleSideSelectionToCombinedIndices_LeadingPadding", Label = "")]
        [InlineData(true, 7, 8, 7, 8, TestDisplayName = "TwoSideDiff_MapsSingleSideSelectionToCombinedIndices_AllPadding", Label = "")]
        [InlineData(false, 7, 9, 8, 10, TestDisplayName = "TwoSideDiff_MapsSingleSideSelectionToCombinedIndices_NewChanges", Label = "")]
        public void TwoSideDiff_MapsSingleSideSelectionToCombinedIndices(bool oldSide, int start, int end, int expectedStart, int expectedEnd)
        {
            var context = new ViewModels.TwoSideTextDiff(Option(), SplitFixture());

            context.GetCombinedRangeForSingleSide(ref start, ref end, oldSide);

            Assert.Equal((expectedStart, expectedEnd), (start, end));
        }

        [Theory]
        [InlineData(true, 3, 0, 8, TestDisplayName = "TwoSideDiff_MapsHunksFromChangedOrPaddingRowsToCombinedRange_OldChange", Label = "")]
        [InlineData(false, 3, 0, 8, TestDisplayName = "TwoSideDiff_MapsHunksFromChangedOrPaddingRowsToCombinedRange_NewChange", Label = "")]
        [InlineData(true, 8, 9, 13, TestDisplayName = "TwoSideDiff_MapsHunksFromChangedOrPaddingRowsToCombinedRange_OldPadding", Label = "")]
        [InlineData(false, 8, 9, 13, TestDisplayName = "TwoSideDiff_MapsHunksFromChangedOrPaddingRowsToCombinedRange_NewInsertion", Label = "")]
        public void TwoSideDiff_MapsHunksFromChangedOrPaddingRowsToCombinedRange(bool oldSide, int selected, int expectedStart, int expectedEnd)
        {
            // The first replacement shifts later side indices by three rows; using a
            // side index directly in the combined diff would select unchanged context.
            var context = new ViewModels.TwoSideTextDiff(Option(), new Models.TextDiff { Lines = Lines("IDDDAAANNNNANN") });
            var start = selected;
            var end = selected;

            context.GetCombinedRangeForBothSides(ref start, ref end, oldSide);

            Assert.Equal((expectedStart, expectedEnd), (start, end));
        }

        [Theory]
        [InlineData("INNDANNI", 3, 1, 6, TestDisplayName = "TextDiff_FindRangeStopsAtIndicatorsOrTwoContextLines_TwoContextLines", Label = "")]
        [InlineData("IDANI", 1, 0, 4, TestDisplayName = "TextDiff_FindRangeStopsAtIndicatorsOrTwoContextLines_Indicators", Label = "")]
        [InlineData("INND", 3, 1, 3, TestDisplayName = "TextDiff_FindRangeStopsAtIndicatorsOrTwoContextLines_EndOfFile", Label = "")]
        [InlineData("INDNANN", 2, 0, 6, TestDisplayName = "TextDiff_FindRangeStopsAtIndicatorsOrTwoContextLines_SingleContextBridge", Label = "")]
        [InlineData("INNNI", 2, -1, -1, TestDisplayName = "TextDiff_FindRangeStopsAtIndicatorsOrTwoContextLines_UnchangedContext", Label = "")]
        public void TextDiff_FindRangeStopsAtIndicatorsOrTwoContextLines(string kinds, int index, int expectedStart, int expectedEnd)
        {
            var lines = Lines(kinds);
            var context = new ViewModels.CombinedTextDiff(Option(), new Models.TextDiff { Lines = lines });

            Assert.Equal((expectedStart, expectedEnd), context.FindRangeByIndex(lines, index));
        }

        [Fact]
        public void TextDiff_SwitchModeKeepsBlockOnlyForMatchingDiffIdentity()
        {
            var diff = new Models.TextDiff { Lines = Lines("NDANANNDD") };
            var combined = new ViewModels.CombinedTextDiff(Option(), diff);
            combined.BlockNavigation.Goto(ViewModels.BlockNavigationDirection.Next);

            var split = combined.SwitchMode();
            var restored = split.SwitchMode();

            Assert.IsType<ViewModels.TwoSideTextDiff>(split);
            Assert.True(split.IsSideBySide());
            Assert.Equal(1, split.BlockNavigation.GetCurrentBlockIndex());
            Assert.IsType<ViewModels.CombinedTextDiff>(restored);
            Assert.False(restored.IsSideBySide());
            Assert.Equal(1, restored.BlockNavigation.GetCurrentBlockIndex());
            Assert.Same(combined.Option, restored.Option);
            Assert.Same(diff, restored.Data);

            foreach (var changed in new[] { Option(path: "other.txt"), Option(originalPath: "other-old.txt"), Option(unstaged: false) })
            {
                var next = new ViewModels.CombinedTextDiff(changed, diff, combined);
                Assert.Equal(0, next.BlockNavigation.GetCurrentBlockIndex());
            }
        }

        [Fact]
        public void TextDiff_ChangedRevisionResetsBlockNavigation()
        {
            var diff = new Models.TextDiff { Lines = Lines("NDANANNDD") };
            var original = new ViewModels.CombinedTextDiff(new Models.DiffOption("base", "tip", new Models.Change { Path = "file.txt" }), diff);
            original.BlockNavigation.Goto(ViewModels.BlockNavigationDirection.Last);
            var same = new ViewModels.CombinedTextDiff(new Models.DiffOption("base", "tip", new Models.Change { Path = "file.txt" }), diff, original);
            var changed = new ViewModels.CombinedTextDiff(new Models.DiffOption("base", "other", new Models.Change { Path = "file.txt" }), diff, original);
            var local = new ViewModels.CombinedTextDiff(new Models.DiffOption(new Models.Change { Path = "file.txt" }, false), diff, original);

            Assert.Equal(2, same.BlockNavigation.GetCurrentBlockIndex());
            Assert.Equal(0, changed.BlockNavigation.GetCurrentBlockIndex());
            Assert.Equal(0, local.BlockNavigation.GetCurrentBlockIndex());
        }

        [Fact]
        public void BlockNavigation_TracksCaretAndClampsNavigationAcrossChangedBlocks()
        {
            var navigation = new ViewModels.BlockNavigation(Lines("NDANANNDD"), 0);
            Assert.Equal(new ViewModels.BlockNavigation.Block(2, 3), navigation.GetCurrentBlock());
            Assert.Equal("1/3", navigation.Indicator);
            Assert.Equal(new ViewModels.BlockNavigation.Block(2, 3), navigation.Goto(ViewModels.BlockNavigationDirection.Prev));
            Assert.Equal(new ViewModels.BlockNavigation.Block(5, 5), navigation.Goto(ViewModels.BlockNavigationDirection.Next));
            Assert.Equal(new ViewModels.BlockNavigation.Block(8, 9), navigation.Goto(ViewModels.BlockNavigationDirection.Next));
            Assert.Equal(new ViewModels.BlockNavigation.Block(8, 9), navigation.Goto(ViewModels.BlockNavigationDirection.Next));
            Assert.Equal("3/3", navigation.Indicator);
            Assert.Equal(new ViewModels.BlockNavigation.Block(2, 3), navigation.Goto(ViewModels.BlockNavigationDirection.First));
            Assert.Equal(new ViewModels.BlockNavigation.Block(8, 9), navigation.Goto(ViewModels.BlockNavigationDirection.Last));

            foreach (var (line, index) in new[] { (0, -1), (1, -1), (2, 0), (3, 0), (4, 0), (5, 1), (7, 1), (8, 2), (9, 2), (10, 2) })
            {
                navigation.UpdateByCaretPosition(line);
                Assert.True(navigation.GetCurrentBlockIndex() == index, $"caret line {line}");
                Assert.Equal(index < 0 ? "-/3" : $"{index + 1}/3", navigation.Indicator);
            }

            var padded = new ViewModels.BlockNavigation(Lines("NXAN"), 20);
            Assert.Equal(new ViewModels.BlockNavigation.Block(2, 3), padded.GetCurrentBlock());
            foreach (var unchanged in new[] { "", "INNN" })
            {
                var empty = new ViewModels.BlockNavigation(Lines(unchanged), 0);
                Assert.Null(empty.GetCurrentBlock());
                Assert.Null(empty.Goto(ViewModels.BlockNavigationDirection.Next));
                Assert.Equal("-/-", empty.Indicator);
            }
        }

        [Theory]
        [InlineData(1, 2, 0, TestDisplayName = "BlockNavigation_AppliedChunkChoosesTheNextRemainingChange_FirstBlock", Label = "")]
        [InlineData(1, 4, 0, TestDisplayName = "BlockNavigation_AppliedChunkChoosesTheNextRemainingChange_TwoBlocks", Label = "")]
        [InlineData(7, 8, 1, TestDisplayName = "BlockNavigation_AppliedChunkChoosesTheNextRemainingChange_WholeLastBlock", Label = "")]
        [InlineData(8, 8, 2, TestDisplayName = "BlockNavigation_AppliedChunkChoosesTheNextRemainingChange_PartialLastBlock", Label = "")]
        [InlineData(9, 9, -1, TestDisplayName = "BlockNavigation_AppliedChunkChoosesTheNextRemainingChange_AfterChanges", Label = "")]
        public void BlockNavigation_AppliedChunkChoosesTheNextRemainingChange(int start, int end, int expectedIndex)
        {
            var navigation = new ViewModels.BlockNavigation(Lines("NDANANNDD"), 0);

            navigation.UpdateByChunk(new ViewModels.TextDiffSelectedChunk(0, 20, start, end, true, false));

            Assert.Equal(expectedIndex, navigation.GetCurrentBlockIndex());
            Assert.Equal(expectedIndex < 0 ? "-/3" : $"{expectedIndex + 1}/3", navigation.Indicator);
        }

        private static Models.DiffOption Option(string path = "file.txt", string originalPath = "old.txt", bool unstaged = true) =>
            new(new Models.Change { Path = path, OriginalPath = originalPath }, unstaged);

        private static Models.TextDiff SplitFixture() => new()
        {
            Lines =
            [
                new() { Type = Models.TextDiffLineType.Indicator, Content = "@@" },
                new() { Type = Models.TextDiffLineType.Normal, Content = "before1" },
                new() { Type = Models.TextDiffLineType.Normal, Content = "before2" },
                new() { Type = Models.TextDiffLineType.Deleted, Content = "old1" },
                new() { Type = Models.TextDiffLineType.Deleted, Content = "old2" },
                new() { Type = Models.TextDiffLineType.Added, Content = "new1" },
                new() { Type = Models.TextDiffLineType.Normal, Content = "between1" },
                new() { Type = Models.TextDiffLineType.Normal, Content = "between2" },
                new() { Type = Models.TextDiffLineType.Added, Content = "insert1" },
                new() { Type = Models.TextDiffLineType.Added, Content = "insert2" },
                new() { Type = Models.TextDiffLineType.Normal, Content = "after" },
                new() { Type = Models.TextDiffLineType.Deleted, Content = "tail1" },
            ],
        };

        private static List<Models.TextDiffLine> Lines(string kinds) => kinds.Select((kind, index) => new Models.TextDiffLine
        {
            Type = kind switch
            {
                'I' => Models.TextDiffLineType.Indicator,
                'N' => Models.TextDiffLineType.Normal,
                'D' => Models.TextDiffLineType.Deleted,
                'A' => Models.TextDiffLineType.Added,
                _ => Models.TextDiffLineType.None,
            },
            Content = $"line{index + 1}",
        }).ToList();
    }
}
