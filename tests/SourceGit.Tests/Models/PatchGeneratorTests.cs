using System.Text;

using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class PatchGeneratorTests
    {
        private const string Header = "diff --git \"a/file.txt\" \"b/file.txt\"\n--- a/file.txt\n+++ b/file.txt\n";

        [Fact]
        public void Generate_CombinedReplacement_WritesCompletePatchWithContext()
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var generator = new PatchGenerator(Option(), ReplacementDiff(), 2, 3, true, false);

            generator.Generate(path, false);

            Assert.Multiple(
                () => Assert.True(generator.IsValid),
                () => Assert.Equal(Header + "@@ -1,3 +1,3 @@\n alpha\n-old\n+new\n omega\n", File.ReadAllText(path)));
        }

        [Theory]
        [MemberData(nameof(SingleSideCases))]
        public void Generate_SingleSideSelection_UsesOnlyThatSidesChanges(bool oldSide, bool revert, string hunkAndBody)
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var generator = new PatchGenerator(Option(), ReplacementDiff(), 2, 3, false, oldSide);

            generator.Generate(path, revert);

            Assert.Equal(Header + hunkAndBody, File.ReadAllText(path));
        }

        [Theory]
        [MemberData(nameof(CombinedAdditionCases))]
        public void Generate_CombinedAdditionOnly_SelectsContextForForwardOrReverseApplication(bool revert, string hunkAndBody)
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var generator = new PatchGenerator(Option(), ReplacementDiff(), 3, 3, true, false);

            generator.Generate(path, revert);

            Assert.Equal(Header + hunkAndBody, File.ReadAllText(path));
        }

        [Theory]
        [InlineData(false, "omega")]
        [InlineData(true, "new")]
        public void Generate_CombinedDeletionOnly_SelectsTailFromTheApplicationSide(bool revert, string tail)
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var generator = new PatchGenerator(Option(), ReplacementDiff(), 2, 2, true, false);

            generator.Generate(path, revert);

            Assert.Equal(Header + "@@ -1,3 +1,2 @@\n alpha\n-old\n " + tail + "\n", File.ReadAllText(path));
        }

        [Theory]
        [InlineData(2, false, TestDisplayName = "Generate_SelectionAcrossHunks_WritesOnlySelectedNonemptyHunks_FirstHunk", Label = "")]
        [InlineData(3, false, TestDisplayName = "Generate_SelectionAcrossHunks_WritesOnlySelectedNonemptyHunks_TrailingIndicator", Label = "")]
        [InlineData(5, true, TestDisplayName = "Generate_SelectionAcrossHunks_WritesOnlySelectedNonemptyHunks_BothHunks", Label = "")]
        public void Generate_SelectionAcrossHunks_WritesOnlySelectedNonemptyHunks(int lastLine, bool includesSecondHunk)
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var diff = new TextDiff
            {
                OldMode = 100644,
                NewMode = 100644,
                Lines =
                [
                    Line(TextDiffLineType.Indicator, "@@ -1,1 +1,2 @@"),
                    Line(TextDiffLineType.Normal, "a"),
                    Line(TextDiffLineType.Added, "first"),
                    Line(TextDiffLineType.Indicator, "@@ -5,1 +6,2 @@"),
                    Line(TextDiffLineType.Normal, "b"),
                    Line(TextDiffLineType.Added, "second"),
                ],
            };

            new PatchGenerator(Option(), diff, 0, lastLine, true, false).Generate(path, false);

            var expected = Header + "@@ -1,1 +1,2 @@\n a\n+first\n";
            if (includesSecondHunk)
                expected += "@@ -5,1 +6,2 @@\n b\n+second\n";
            Assert.Equal(expected, File.ReadAllText(path));
        }

        [Theory]
        [MemberData(nameof(SingleSideMultiHunkCases))]
        public void Generate_SingleSideAcrossHunks_AdjustsForChangesOmittedFromEarlierHunk(bool oldSide, bool revert, string hunkAndBody)
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var diff = new TextDiff
            {
                OldMode = 100644,
                NewMode = 100644,
                Lines =
                [
                    Line(TextDiffLineType.Indicator, "@@ -1,1 +1,1 @@"),
                    Line(TextDiffLineType.Deleted, "old-a"),
                    Line(TextDiffLineType.Added, "new-a"),
                    Line(TextDiffLineType.Indicator, "@@ -5,1 +5,1 @@"),
                    Line(TextDiffLineType.Deleted, "old-b"),
                    Line(TextDiffLineType.Added, "new-b"),
                ],
            };

            new PatchGenerator(Option(), diff, 0, 5, false, oldSide).Generate(path, revert);

            Assert.Equal(Header + hunkAndBody, File.ReadAllText(path));
        }

        [Theory]
        [InlineData(TextDiffLineType.Added, "@@ -1,1 +1,2 @@", "@@ -5,1 +6,2 @@", "@@ -5,1 +5,2 @@")]
        [InlineData(TextDiffLineType.Deleted, "@@ -1,2 +1,1 @@", "@@ -6,1 +5,2 @@", "@@ -6,1 +6,2 @@")]
        public void Generate_LaterHunk_AdjustsNewStartForIgnoredChanges(TextDiffLineType earlierChange, string firstIndicator, string nextIndicator, string expectedIndicator)
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var diff = new TextDiff
            {
                OldMode = 100644,
                NewMode = 100644,
                Lines =
                [
                    Line(TextDiffLineType.Indicator, firstIndicator),
                    Line(TextDiffLineType.Normal, "a"),
                    Line(earlierChange, "first"),
                    Line(TextDiffLineType.Indicator, nextIndicator),
                    Line(TextDiffLineType.Normal, "b"),
                    Line(TextDiffLineType.Added, "second"),
                ],
            };
            var generator = new PatchGenerator(Option(), diff, 3, 5, true, false);

            generator.Generate(path, false);

            Assert.Equal(Header + expectedIndicator + "\n b\n+second\n", File.ReadAllText(path));
        }

        [Theory]
        [MemberData(nameof(FileModeCases))]
        public void Generate_FileModes_EmitsExactHeaderAndNoNewlineMarker(int oldMode, int newMode, bool revert, string expected)
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var deleting = newMode == 0 && oldMode != 0;
            var content = Line(deleting ? TextDiffLineType.Deleted : TextDiffLineType.Added, "content");
            content.NoNewLineEndOfFile = true;
            var diff = new TextDiff
            {
                OldMode = oldMode,
                NewMode = newMode,
                OldHash = "aaaa",
                NewHash = "bbbb",
                Lines =
                [
                    Line(TextDiffLineType.Indicator, deleting ? "@@ -1,1 +0,0 @@" : "@@ -0,0 +1,1 @@"),
                    content,
                ],
            };

            new PatchGenerator(Option(), diff, 0, 1, true, false).Generate(path, revert);

            Assert.Equal(expected, File.ReadAllText(path));
        }

        [Fact]
        public void Generate_RawContent_PreservesBytesInsteadOfDisplayText()
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var diff = new TextDiff
            {
                OldMode = 100644,
                NewMode = 100644,
                Lines =
                [
                    Line(TextDiffLineType.Indicator, "@@ -0,0 +1,1 @@"),
                    new TextDiffLine { Type = TextDiffLineType.Added, Content = "display", RawContent = [0xe9] },
                ],
            };

            new PatchGenerator(Option(), diff, 0, 1, true, false).Generate(path, false);

            var expected = Encoding.UTF8.GetBytes(Header + "@@ -0,0 +1,1 @@\n+").Concat(new byte[] { 0xe9, 0x0a }).ToArray();
            Assert.Equal(expected, File.ReadAllBytes(path));
        }

        [Theory]
        [InlineData(1, true, false, TestDisplayName = "Generate_SelectionWithoutApplicableChanges_DoesNotCreateFile_NormalContext", Label = "")]
        [InlineData(3, false, true, TestDisplayName = "Generate_SelectionWithoutApplicableChanges_DoesNotCreateFile_AdditionOnOldSide", Label = "")]
        [InlineData(2, false, false, TestDisplayName = "Generate_SelectionWithoutApplicableChanges_DoesNotCreateFile_DeletionOnNewSide", Label = "")]
        public void Generate_SelectionWithoutApplicableChanges_DoesNotCreateFile(int selectedLine, bool combined, bool oldSide)
        {
            using var directory = new TestDirectory();
            var path = Path.Combine(directory.Path, "selection.patch");
            var generator = new PatchGenerator(Option(), ReplacementDiff(), selectedLine, selectedLine, combined, oldSide);

            generator.Generate(path, false);

            Assert.Multiple(
                () => Assert.False(generator.IsValid),
                () => Assert.False(File.Exists(path)));
        }

        public static IEnumerable<TheoryDataRow<bool, bool, string>> SingleSideCases()
        {
            yield return new TheoryDataRow<bool, bool, string>(true, false, "@@ -1,3 +1,2 @@\n alpha\n-old\n omega\n")
            {
                TestDisplayName = "Generate_SingleSideSelection_UsesOnlyThatSidesChanges_OldSideForward",
                Label = "",
            };
            yield return new TheoryDataRow<bool, bool, string>(false, false, "@@ -1,3 +1,4 @@\n alpha\n old\n+new\n omega\n")
            {
                TestDisplayName = "Generate_SingleSideSelection_UsesOnlyThatSidesChanges_NewSideForward",
                Label = "",
            };
            yield return new TheoryDataRow<bool, bool, string>(true, true, "@@ -1,4 +1,3 @@\n alpha\n-old\n new\n omega\n")
            {
                TestDisplayName = "Generate_SingleSideSelection_UsesOnlyThatSidesChanges_OldSideReverse",
                Label = "",
            };
            yield return new TheoryDataRow<bool, bool, string>(false, true, "@@ -1,2 +1,3 @@\n alpha\n+new\n omega\n")
            {
                TestDisplayName = "Generate_SingleSideSelection_UsesOnlyThatSidesChanges_NewSideReverse",
                Label = "",
            };
        }

        public static IEnumerable<TheoryDataRow<bool, string>> CombinedAdditionCases()
        {
            yield return new TheoryDataRow<bool, string>(false, "@@ -1,3 +1,4 @@\n alpha\n old\n+new\n omega\n")
            {
                TestDisplayName = "Generate_CombinedAdditionOnly_SelectsContextForForwardOrReverseApplication_Forward",
                Label = "",
            };
            yield return new TheoryDataRow<bool, string>(true, "@@ -1,2 +1,3 @@\n alpha\n+new\n omega\n")
            {
                TestDisplayName = "Generate_CombinedAdditionOnly_SelectsContextForForwardOrReverseApplication_Reverse",
                Label = "",
            };
        }

        public static IEnumerable<TheoryDataRow<bool, bool, string>> SingleSideMultiHunkCases()
        {
            yield return new TheoryDataRow<bool, bool, string>(true, false, "@@ -1,1 +1,0 @@\n-old-a\n@@ -5,1 +4,0 @@\n-old-b\n")
            {
                TestDisplayName = "Generate_SingleSideAcrossHunks_AdjustsForChangesOmittedFromEarlierHunk_OldSideForward",
                Label = "",
            };
            yield return new TheoryDataRow<bool, bool, string>(false, true, "@@ -1,0 +1,1 @@\n+new-a\n@@ -5,0 +6,1 @@\n+new-b\n")
            {
                TestDisplayName = "Generate_SingleSideAcrossHunks_AdjustsForChangesOmittedFromEarlierHunk_NewSideReverse",
                Label = "",
            };
        }

        public static IEnumerable<TheoryDataRow<int, int, bool, string>> FileModeCases()
        {
            const string opening = "diff --git \"a/file.txt\" \"b/file.txt\"\n";
            const string add = "+++ b/file.txt\n@@ -0,0 +1,1 @@\n+content\n\\ No newline at end of file\n";
            yield return new TheoryDataRow<int, int, bool, string>(0, 100644, false, opening + "new file mode 100644\n--- /dev/null\n" + add)
            {
                TestDisplayName = "Generate_FileModes_EmitsExactHeaderAndNoNewlineMarker_NewFile",
                Label = "",
            };
            yield return new TheoryDataRow<int, int, bool, string>(0, 100644, true, opening + "index aaaa..bbbb\n--- a/file.txt\n" + add)
            {
                TestDisplayName = "Generate_FileModes_EmitsExactHeaderAndNoNewlineMarker_RevertingNewFile",
                Label = "",
            };
            yield return new TheoryDataRow<int, int, bool, string>(0, 0, false, opening + "index aaaa..bbbb\n--- a/file.txt\n" + add)
            {
                TestDisplayName = "Generate_FileModes_EmitsExactHeaderAndNoNewlineMarker_UnknownModes",
                Label = "",
            };
            yield return new TheoryDataRow<int, int, bool, string>(100644, 0, false, opening + "index aaaa..bbbb 100644\n--- a/file.txt\n+++ b/file.txt\n@@ -1,1 +0,0 @@\n-content\n\\ No newline at end of file\n")
            {
                TestDisplayName = "Generate_FileModes_EmitsExactHeaderAndNoNewlineMarker_DeletedFile",
                Label = "",
            };
        }

        private static DiffOption Option() => new(new Change { Path = "file.txt", WorkTree = ChangeState.Modified }, true);

        private static TextDiff ReplacementDiff() => new()
        {
            OldMode = 100644,
            NewMode = 100644,
            Lines =
            [
                Line(TextDiffLineType.Indicator, "@@ -1,3 +1,3 @@"),
                Line(TextDiffLineType.Normal, "alpha"),
                Line(TextDiffLineType.Deleted, "old"),
                Line(TextDiffLineType.Added, "new"),
                Line(TextDiffLineType.Normal, "omega"),
            ],
        };

        private static TextDiffLine Line(TextDiffLineType type, string text) =>
            new() { Type = type, Content = text, RawContent = Encoding.UTF8.GetBytes(text) };
    }
}
