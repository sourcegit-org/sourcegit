using System.Text;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Integration")]
    public class GitPathParsingTests
    {
        [Theory]
        [InlineData("café name", TestDisplayName = "CompareRevisions_UnicodeAndSpaces_PreservesPaths", Label = "")]
        [InlineData("a -> b", TestDisplayName = "CompareRevisions_LiteralArrow_PreservesPaths", Label = "")]
        [InlineData("quoted\"name", TestDisplayName = "CompareRevisions_DoubleQuote_PreservesPaths", Label = "")]
        [InlineData("tab\tline\nbreak", TestDisplayName = "CompareRevisions_TabAndNewline_PreservesPaths", Label = "")]
        public async Task CompareRevisions_NulDelimitedPaths_PreservesModifiedAndRenamedNames(string name)
        {
            using var repo = new GitRepository();
            var originalPath = $"old-{name}.txt";
            var renamedPath = $"new-{name}.txt";
            var modifiedPath = $"modified-{name}.txt";
            var parent = await WriteRevisionAsync(repo, null,
                (originalPath, "unchanged renamed content\n"), (modifiedPath, "before edit\n"));
            var child = await WriteRevisionAsync(repo, parent,
                (renamedPath, "unchanged renamed content\n"), (modifiedPath, "after edit\n"));

            var changes = await new Commands.CompareRevisions(repo.Path, parent, child).ReadAsync();

            Assert.Equal(new[]
            {
                (modifiedPath, "", Models.ChangeState.Modified, Models.ChangeState.None),
                (renamedPath, originalPath, Models.ChangeState.Renamed, Models.ChangeState.None),
            }, changes.Select(c => (c.Path, c.OriginalPath, c.Index, c.WorkTree)));
        }

        [Fact]
        public async Task CompareRevisions_CopiedPath_PreservesOriginalAndDestinationNames()
        {
            using var repo = new GitRepository();
            const string originalPath = "source-quoted\"name.txt";
            const string copiedPath = "copy-tab\tname.txt";
            await repo.GitAsync("config", "diff.renames", "copies");
            var parent = await WriteRevisionAsync(repo, null, (originalPath, "copied bytes\n"));
            var child = await WriteRevisionAsync(repo, parent,
                (originalPath, "modified source bytes\n"), (copiedPath, "copied bytes\n"));

            var changes = await new Commands.CompareRevisions(repo.Path, parent, child).ReadAsync();

            Assert.Equal(new[]
            {
                (copiedPath, originalPath, Models.ChangeState.Copied, Models.ChangeState.None),
                (originalPath, "", Models.ChangeState.Modified, Models.ChangeState.None),
            }, changes.Select(c => (c.Path, c.OriginalPath, c.Index, c.WorkTree)));
        }

        private static async Task<string> WriteRevisionAsync(GitRepository repo, string? parent,
            params (string Path, string Content)[] files)
        {
            // Write Git objects directly so Windows can inspect names it cannot check out.
            // No test depends on creating files containing quotes, tabs, or newlines on disk.
            using var tree = new MemoryStream();
            var contentFile = repo.SiblingPath("blob-content");
            foreach (var (path, content) in files.OrderBy(f => f.Path, StringComparer.Ordinal))
            {
                await File.WriteAllTextAsync(contentFile, content, new UTF8Encoding(false), TestContext.Current.CancellationToken);
                var blob = (await repo.GitAsync("hash-object", "-w", "--", contentFile)).Trim();
                tree.Write(Encoding.UTF8.GetBytes($"100644 {path}\0"));
                tree.Write(Convert.FromHexString(blob));
            }

            var treeFile = repo.SiblingPath("tree-content");
            await File.WriteAllBytesAsync(treeFile, tree.ToArray(), TestContext.Current.CancellationToken);
            var treeHash = (await repo.GitAsync("hash-object", "-t", "tree", "-w", "--", treeFile)).Trim();
            var arguments = new List<string> { "commit-tree", treeHash, "-m", "Path parsing fixture" };
            if (parent != null)
                arguments.AddRange(["-p", parent]);
            return (await repo.GitAsync(arguments.ToArray())).Trim();
        }
    }
}
