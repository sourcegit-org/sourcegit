using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class MergeConflictEditorTests
    {
        [Fact]
        public void MergeEditor_ParsesStandardConflictsAndRetainsCommonLines()
        {
            using var directory = new TestDirectory();
            var content = string.Join('\n', new[]
            {
                "prefix", "<<<<<<< ours", "ours-one", "ours-two", "=======", "theirs-one", ">>>>>>> theirs",
                "between", "<<<<<<< ours-second", "ours-last", "=======", "theirs-last", ">>>>>>> theirs-second", "suffix",
            });
            var editor = CreateEditor(directory, content);

            Assert.Equal(new[] { (1, 6), (8, 12) }, editor.ConflictRegions.Select(x => (x.StartLineInOriginal, x.EndLineInOriginal)));
            Assert.Equal(new[] { "ours-one", "ours-two" }, editor.ConflictRegions[0].OursContent);
            Assert.Equal(new[] { "theirs-one" }, editor.ConflictRegions[0].TheirsContent);
            Assert.Equal(new[] { "ours-last" }, editor.ConflictRegions[1].OursContent);
            Assert.Equal(new[] { "theirs-last" }, editor.ConflictRegions[1].TheirsContent);
            Assert.Equal(new[]
            {
                ("<<<<<<< ours", ">>>>>>> theirs"), ("<<<<<<< ours-second", ">>>>>>> theirs-second"),
            }, editor.ConflictRegions.Select(x => (x.StartMarker, x.EndMarker)));
            Assert.Equal(content.Split('\n'), editor.ResultLines.Select(x => x.Content));
            Assert.Equal(new[]
            {
                ("prefix", "1"), ("ours-one", "2"), ("ours-two", "3"), ("between", "4"), ("ours-last", "5"), ("suffix", "6"),
            }, editor.OursLines.Where(x => x.Type != Models.ConflictLineType.None).Select(x => (x.Content, x.LineNumber)));
            Assert.Equal(new[]
            {
                ("prefix", "1"), ("theirs-one", "2"), ("between", "3"), ("theirs-last", "4"), ("suffix", "5"),
            }, editor.TheirsLines.Where(x => x.Type != Models.ConflictLineType.None).Select(x => (x.Content, x.LineNumber)));
            Assert.Equal(2, editor.UnsolvedCount);
            Assert.Equal(7, editor.MaxLineNumber);
            Assert.All(new[] { 0, 7, 13, -1, 14 }.Select(editor.GetLineState), item => Assert.Equal(Models.ConflictLineState.Normal, item));
            Assert.All(new[] { 1, 8 }.Select(editor.GetLineState), item => Assert.Equal(Models.ConflictLineState.ConflictBlockStart, item));
            Assert.All(new[] { 6, 12 }.Select(editor.GetLineState), item => Assert.Equal(Models.ConflictLineState.ConflictBlockEnd, item));
            Assert.All(new[] { 2, 3, 4, 5, 9, 10, 11 }.Select(editor.GetLineState), item => Assert.Equal(Models.ConflictLineState.ConflictBlock, item));
        }

        [Theory]
        [InlineData(Models.ConflictResolution.UseOurs, TestDisplayName = "MergeEditor_ResolveUsesRequestedOrderAndUndoRestoresMarkers_Ours", Label = "")]
        [InlineData(Models.ConflictResolution.UseTheirs, TestDisplayName = "MergeEditor_ResolveUsesRequestedOrderAndUndoRestoresMarkers_Theirs", Label = "")]
        [InlineData(Models.ConflictResolution.UseBothMineFirst, TestDisplayName = "MergeEditor_ResolveUsesRequestedOrderAndUndoRestoresMarkers_OursFirst", Label = "")]
        [InlineData(Models.ConflictResolution.UseBothTheirsFirst, TestDisplayName = "MergeEditor_ResolveUsesRequestedOrderAndUndoRestoresMarkers_TheirsFirst", Label = "")]
        public void MergeEditor_ResolveUsesRequestedOrderAndUndoRestoresMarkers(Models.ConflictResolution resolution)
        {
            using var directory = new TestDirectory();
            var editor = CreateEditor(directory, StandardConflict);
            SelectFirst(editor);

            editor.Resolve(resolution);

            var expected = resolution switch
            {
                Models.ConflictResolution.UseOurs => new[] { "prefix", "ours1", "ours2", "suffix" },
                Models.ConflictResolution.UseTheirs => new[] { "prefix", "theirs", "suffix" },
                Models.ConflictResolution.UseBothMineFirst => new[] { "prefix", "ours1", "ours2", "theirs", "suffix" },
                _ => new[] { "prefix", "theirs", "ours1", "ours2", "suffix" },
            };
            Assert.Equal(expected, editor.ResultLines.Where(x => x.Type != Models.ConflictLineType.None).Select(x => x.Content));
            Assert.Equal(Enumerable.Range(1, expected.Length).Select(x => x.ToString()), editor.ResultLines.Where(x => x.Type != Models.ConflictLineType.None).Select(x => x.LineNumber));
            Assert.True(editor.ResultLines.Count == 8, "Resolution preserves aligned panel height through padding.");
            Assert.Equal(0, editor.UnsolvedCount);
            Assert.True(editor.ConflictRegions[0].IsResolved);
            Assert.Equal(resolution, editor.ConflictRegions[0].ResolutionType);
            Assert.Null(editor.SelectedChunk);
            Assert.Equal(Models.ConflictLineState.ResolvedBlockStart, editor.GetLineState(1));
            Assert.Equal(Models.ConflictLineState.ResolvedBlockEnd, editor.GetLineState(6));
            Assert.Equal(Models.ConflictLineState.Normal, editor.GetLineState(7));

            SelectFirst(editor);
            editor.Resolve(Models.ConflictResolution.None);
            Assert.Equal(StandardConflict.Split('\n'), editor.ResultLines.Select(x => x.Content));
            Assert.Equal(1, editor.UnsolvedCount);
            Assert.False(editor.ConflictRegions[0].IsResolved);
            Assert.Equal(Models.ConflictResolution.None, editor.ConflictRegions[0].ResolutionType);
            Assert.Equal(Models.ConflictLineState.ConflictBlockStart, editor.GetLineState(1));
            Assert.Equal(Models.ConflictLineState.ConflictBlockEnd, editor.GetLineState(6));
            Assert.Null(editor.SelectedChunk);
        }

        [Fact]
        public void MergeEditor_InvalidOrRepeatedResolutionLeavesContentUnchanged()
        {
            using var directory = new TestDirectory();
            var editor = CreateEditor(directory, StandardConflict);
            editor.Resolve(Models.ConflictResolution.UseOurs);
            Assert.Equal(StandardConflict.Split('\n'), editor.ResultLines.Select(x => x.Content));
            SelectFirst(editor);
            editor.Resolve("not a resolution");
            editor.Resolve(Models.ConflictResolution.None);
            Assert.Equal(1, editor.UnsolvedCount);
            Assert.Equal(StandardConflict.Split('\n'), editor.ResultLines.Select(x => x.Content));

            editor.Resolve(Models.ConflictResolution.UseOurs);
            SelectFirst(editor);
            editor.Resolve(Models.ConflictResolution.UseTheirs);
            Assert.Equal(Models.ConflictResolution.UseOurs, editor.ConflictRegions[0].ResolutionType);
            Assert.Equal(new[] { "prefix", "ours1", "ours2", "suffix" }, editor.ResultLines.Where(x => x.Type != Models.ConflictLineType.None).Select(x => x.Content));
            Assert.Equal(0, editor.UnsolvedCount);
        }

        [Fact]
        public async Task MergeEditor_UnresolvedSaveReportsErrorWithoutChangingFile()
        {
            using var directory = new TestDirectory();
            var editor = CreateEditor(directory, StandardConflict);
            var file = System.IO.Path.Combine(directory.Path, "conflict.txt");
            var before = File.ReadAllBytes(file);

            Assert.False(await editor.SaveAndStageAsync());

            Assert.Equal("Cannot save: there are still unresolved conflicts.", editor.Error);
            Assert.Equal(before, File.ReadAllBytes(file));
            Assert.Equal(1, editor.UnsolvedCount);
            editor.ClearErrorMessage();
            Assert.Empty(editor.Error);
        }

        [Fact]
        public void MergeEditor_BinaryInputReportsUnsupported()
        {
            using var directory = new TestDirectory();
            var editor = CreateEditor(directory, "before\0after");

            Assert.Equal("Binary file is not supported.", editor.Error);
            Assert.Empty(editor.ConflictRegions);
            Assert.Empty(editor.OursLines);
            Assert.Empty(editor.TheirsLines);
            Assert.Empty(editor.ResultLines);
        }

        [Fact]
        public async Task MergeEditor_MissingFileHasNoConflictsAndSaveCompletesWithoutWriting()
        {
            using var directory = new TestDirectory();
            var repo = new ViewModels.Repository(false, directory.Path, directory.CreateDirectory(".git"));
            var editor = new ViewModels.MergeConflictEditor(repo, new Models.Commit { SHA = new string('1', 40) }, "missing.txt");

            Assert.Empty(editor.ConflictRegions);
            Assert.Empty(editor.ResultLines);
            Assert.Equal(0, editor.UnsolvedCount);
            Assert.Empty(editor.Error);
            Assert.True(await editor.SaveAndStageAsync());
            Assert.False(File.Exists(System.IO.Path.Combine(directory.Path, "missing.txt")));
        }

        private static ViewModels.MergeConflictEditor CreateEditor(TestDirectory directory, string content)
        {
            directory.WriteFile("conflict.txt", content);
            var repo = new ViewModels.Repository(false, directory.Path, directory.CreateDirectory(".git"));
            return new ViewModels.MergeConflictEditor(repo, new Models.Commit { SHA = new string('1', 40) }, "conflict.txt");
        }

        private static void SelectFirst(ViewModels.MergeConflictEditor editor) =>
            editor.SelectedChunk = new Models.ConflictSelectedChunk(0, 60, 0, Models.ConflictPanelType.Result, editor.ConflictRegions[0].IsResolved);

        private const string StandardConflict = "prefix\n<<<<<<< ours\nours1\nours2\n=======\ntheirs\n>>>>>>> theirs\nsuffix";
    }
}
